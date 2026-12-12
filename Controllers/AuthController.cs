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
   public class AuthController(IUserStore users, IOptions<Settings> settings, HubConnections connections, IMediaLibraryProvider libraries, Services.IScannerService scanner, ILogger<AuthController> logger) : Controller
   {
      public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;

      /// <summary>The name of the rate limiting policy of the signing in and the setup.</summary>
      public const string RateLimit = "auth";

      private bool Enabled => settings.Value.Security.Authentication.Enabled;

      public record Credentials(string? Username, string? Password, bool Remember = false);

      public record PasswordChange(string? Current, string? Password);

      private object Status()
      {
         var user = Enabled && User.Identity?.IsAuthenticated == true && User.Id() is string id ? users.Get(id) : null;

         return new
         {
            Enabled,
            // The first admin is yet to be created
            Setup = Enabled && !users.Any,
            User = user is null ? null : new { user.Id, user.Username, user.Role },
         };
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

         if (!Usernames.IsValid(Usernames.Normalize(credentials.Username))) return BadRequest(new { message = Usernames.Rule });
         if (!Passwords.IsValid(credentials.Password)) return BadRequest(new { message = Passwords.Rule });

         // The first admin takes over the default core and with it the library there already is
         var user = users.Create(credentials.Username!, credentials.Password!, UserRoles.Admin, core: null, first: true);

         if (user is null) return Conflict(new { message = "The setup has already been completed." });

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

         return Ok(new { Enabled = true, Setup = false, User = new { user.Id, user.Username, user.Role } });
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

         return Ok(new { Enabled = true, Setup = false, User = new { user.Id, user.Username, user.Role } });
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
   }
}
