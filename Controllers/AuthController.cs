/*
 *  Copyright © 2024 Travelonium AB
 *
 *  This file is part of Arcadeia.
 *
 *  Arcadeia is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU Affero General Public License as published
 *  by the Free Software Foundation, either version 3 of the License, or
 *  (at your option) any later version.
 *
 *  Arcadeia is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 *  GNU Affero General Public License for more details.
 *
 *  You should have received a copy of the GNU Affero General Public License
 *  along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
 *
 */

using Arcadeia.Configuration;
using Arcadeia.Hubs;
using Arcadeia.Security;
using Arcadeia.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Arcadeia.Controllers
{
   [ApiController]
   [Route("api/[controller]")]
   public class AuthController(IUserStore users, IOptions<Settings> settings, HubConnections connections, IMediaLibraryProvider libraries, Services.IScannerService scanner, ISetupToken setupToken, ILogger<AuthController> logger) : Controller
   {
      public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;

      /// <summary>The name of the rate limiting policy of the signing in and the setup.</summary>
      public const string RateLimit = "auth";

      private bool Enabled => settings.Value.Security.Authentication.Enabled;

      public record Credentials(string? Username, string? Password, bool Remember = false, string? Token = null);

      public record PasswordChange(string? Current, string? Password);

      public record Profile(string? Nickname);

      private object Status()
      {
         var user = Enabled && User.Identity?.IsAuthenticated == true && User.Id() is string id ? users.Get(id) : null;

         return new
         {
            Enabled,
            // The first admin is yet to be created
            Setup = Enabled && !users.Any,
            User = user is null ? null : Describe(user),
         };
      }

      /// <summary>What's told of a user to themselves.</summary>
      private static object Describe(User user) => new { user.Id, user.Username, user.Nickname, user.Role, user.Picture };

      /// <summary>A picture as it's sent: it's of one user alone, and another is asked for by another address.</summary>
      internal static IActionResult Picture(Controller controller, byte[]? picture)
      {
         if (picture is null) return controller.NotFound();

         controller.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
         controller.Response.Headers.XContentTypeOptions = "nosniff";

         return controller.File(picture, ProfilePicture.ContentType);
      }

      private Task SignInAsync(User user, bool remember)
      {
         return HttpContext.SignInAsync(Scheme, Access.Principal(user, Scheme), new AuthenticationProperties { IsPersistent = remember });
      }

      // GET: /api/auth/status
      [HttpGet("status")]
      [AllowAnonymous]
      [Produces("application/json")]
      public IActionResult Get()
      {
         Response.Headers.CacheControl = "no-store";

         return Ok(Status());
      }

      // POST: /api/auth/setup
      /// <summary>Creates the first admin, which is possible only while there's no user.</summary>
      [HttpPost("setup")]
      [AllowAnonymous]
      [EnableRateLimiting(RateLimit)]
      [Produces("application/json")]
      public async Task<IActionResult> Setup([FromBody] Credentials credentials)
      {
         if (!Enabled) return NotFound(new { message = "The authentication is disabled." });

         if (users.Any) return Conflict(new { message = "The setup has already been completed." });

         // An empty user store also happens when the data directory is lost or moved while a library
         // and its index remain, so the empty store alone can't be the gate: a token made at start
         // and readable only by someone with access to the host is asked for as proof of that access.
         // With no token (none was made, as after the last admin is removed while running) this fails
         // closed too, since Matches is false.
         if (!setupToken.Matches(credentials.Token))
         {
            return Unauthorized(new { message = "The setup token is missing or wrong. It's in the application log of the first start and in the setup.token file beside the data." });
         }

         if (!Usernames.IsValid(Usernames.Normalize(credentials.Username))) return BadRequest(new { message = Usernames.Rule });
         if (!Passwords.IsValid(credentials.Password)) return BadRequest(new { message = Passwords.Rule });

         // The first admin takes over the default core and with it the library there already is
         var user = users.Create(credentials.Username!, credentials.Password!, UserRoles.Admin, core: null, first: true);

         if (user is null) return Conflict(new { message = "The setup has already been completed." });

         // The token has served its purpose; it's forgotten and its file removed so it can't be reused.
         setupToken.Consume();

         logger.LogInformation("Setup Completed By: {}", user.Username);

         try
         {
            // Their home is made, and watched along with what the library already had
            await libraries.CreateAsync(user);
            scanner.Refresh();
         }
         catch (Exception e)
         {
            logger.LogWarning("Failed To Prepare The Library Of: {}, Because: {}", user.Username, e.Message);
         }

         await SignInAsync(user, credentials.Remember);

         return Ok(new { Enabled = true, Setup = false, User = Describe(user) });
      }

      // POST: /api/auth/login
      [HttpPost("login")]
      [AllowAnonymous]
      [EnableRateLimiting(RateLimit)]
      [Produces("application/json")]
      public async Task<IActionResult> Login([FromBody] Credentials credentials)
      {
         if (!Enabled) return NotFound(new { message = "The authentication is disabled." });

         var user = users.Find(credentials.Username ?? "");

         if (user is null || user.Disabled || !users.VerifyPassword(user, credentials.Password ?? ""))
         {
            logger.LogWarning("Failed Sign In: {} From: {}", Usernames.Normalize(credentials.Username), HttpContext.Connection.RemoteIpAddress);

            return Unauthorized(new { message = "The username or the password is incorrect." });
         }

         await SignInAsync(user, credentials.Remember);

         return Ok(new { Enabled = true, Setup = false, User = Describe(user) });
      }

      // POST: /api/auth/logout
      [HttpPost("logout")]
      [AllowAnonymous]
      [Produces("application/json")]
      public async Task<IActionResult> Logout()
      {
         var id = User.Id();

         await HttpContext.SignOutAsync(Scheme);

         if (id is not null && Enabled) connections.Drop(id);

         return Ok();
      }

      // POST: /api/auth/password
      /// <summary>Changes the password of the caller, who stays signed in here and nowhere else.</summary>
      [HttpPost("password")]
      [EnableRateLimiting(RateLimit)]
      [Produces("application/json")]
      public async Task<IActionResult> Password([FromBody] PasswordChange change)
      {
         if (!Enabled) return NotFound(new { message = "The authentication is disabled." });

         var user = User.Id() is string id ? users.Get(id) : null;

         if (user is null) return Unauthorized(new { message = "Sign in first." });

         if (!users.VerifyPassword(user, change.Current ?? "")) return BadRequest(new { message = "The current password is incorrect." });
         if (!Passwords.IsValid(change.Password)) return BadRequest(new { message = Passwords.Rule });

         user = users.SetPassword(user.Id, change.Password!);

         if (user is null) return NotFound(new { message = "There's no such user." });

         connections.Drop(user.Id);

         await SignInAsync(user, false);

         return Ok();
      }

      // PATCH: /api/auth/profile
      /// <summary>Changes what the caller is called, which is by their username when it's nothing.</summary>
      [HttpPatch("profile")]
      [Produces("application/json")]
      public IActionResult PatchProfile([FromBody] Profile profile)
      {
         if (!Enabled) return NotFound(new { message = "The authentication is disabled." });

         var user = User.Id() is string id ? users.Get(id) : null;

         if (user is null) return Unauthorized(new { message = "Sign in first." });

         var nickname = Nicknames.Normalize(profile.Nickname);

         if (!Nicknames.IsValid(nickname)) return BadRequest(new { message = Nicknames.Rule });

         // Change the nickname alone through a narrow store mutation that re-reads under the lock,
         // so a profile request in flight can't write back a whole stale record and undo an admin's
         // disable, demotion, password reset or folder change to this account.
         var updated = users.SetNickname(user.Id, nickname);

         if (updated is null) return NotFound(new { message = "There's no such user." });

         return Ok(Describe(updated));
      }

      // GET: /api/auth/picture
      /// <summary>The picture of the caller.</summary>
      [HttpGet("picture")]
      public IActionResult GetPicture()
      {
         if (!Enabled) return NotFound(new { message = "The authentication is disabled." });

         return User.Id() is string id ? Picture(this, users.GetPicture(id)) : Unauthorized(new { message = "Sign in first." });
      }

      // PUT: /api/auth/picture
      /// <summary>Sets the picture of the caller to one made of the image they upload.</summary>
      [HttpPut("picture")]
      [RequestSizeLimit(ProfilePicture.MaximumLength + 64 * 1024)]
      [RequestFormLimits(MultipartBodyLengthLimit = ProfilePicture.MaximumLength + 64 * 1024)]
      [Produces("application/json")]
      public async Task<IActionResult> PutPicture(IFormFile? picture, CancellationToken cancellationToken)
      {
         if (!Enabled) return NotFound(new { message = "The authentication is disabled." });

         if (User.Id() is not string id) return Unauthorized(new { message = "Sign in first." });

         if (picture is null || picture.Length == 0 || picture.Length > ProfilePicture.MaximumLength) return BadRequest(new { message = ProfilePicture.Rule });

         using var stream = new MemoryStream((int)picture.Length);

         await picture.CopyToAsync(stream, cancellationToken);

         // Decoding the image allocates memory in proportion to its pixels, so only a few run at once.
         // This is a wait, not a refusal: an ordinary upload is admitted, a burst is merely serialised.
         byte[]? made;

         await ProfilePicture.DecodeGate.WaitAsync(cancellationToken);

         try
         {
            made = ProfilePicture.Make(stream.ToArray());
         }
         finally
         {
            ProfilePicture.DecodeGate.Release();
         }

         if (made is null) return BadRequest(new { message = ProfilePicture.Rule });

         var user = users.SetPicture(id, made);

         return user is null ? NotFound(new { message = "There's no such user." }) : Ok(Describe(user));
      }

      // DELETE: /api/auth/picture
      [HttpDelete("picture")]
      [Produces("application/json")]
      public IActionResult DeletePicture()
      {
         if (!Enabled) return NotFound(new { message = "The authentication is disabled." });

         if (User.Id() is not string id) return Unauthorized(new { message = "Sign in first." });

         var user = users.SetPicture(id, null);

         return user is null ? NotFound(new { message = "There's no such user." }) : Ok(Describe(user));
      }
   }
}
