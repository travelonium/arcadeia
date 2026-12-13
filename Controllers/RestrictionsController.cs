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

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authorization;
using Arcadeia.Configuration;
using Arcadeia.Security;
using Arcadeia.Services;
using Arcadeia.Users;

namespace Arcadeia.Controllers
{
   /// <summary>
   /// What the admins hide from the users: files and folders that are left out of the libraries
   /// of those named, with nothing changed on the disk.
   /// </summary>
   [ApiController]
   [Route("api/[controller]")]
   [Authorize(Policy = Access.Admin)]
   public class RestrictionsController(IRestrictionStore restrictions,
                                       RestrictionService service,
                                       IUserStore users,
                                       IOptionsMonitor<Settings> settings) : Controller
   {
      public record Hidden(List<string>? Users, List<string>? Roles);

      private bool Enabled => settings.CurrentValue.Security.Authentication.Enabled;

      private NotFoundObjectResult Disabled() => NotFound(new { message = "There are no users on this instance." });

      private static object Describe(Restriction restriction) => new
      {
         restriction.Path,
         restriction.Users,
         restriction.Roles,
         Exists = Directory.Exists(restriction.Path) || System.IO.File.Exists(restriction.Path),
      };

      /// <summary>The path as it's kept, or null with what's wrong with it.</summary>
      private string? Validate(string? path, out string? error)
      {
         error = null;

         var fullPath = (path is not null && Path.IsPathRooted(path)) ? LibraryPaths.Normalize(path) : null;

         if (fullPath is null || fullPath == Path.GetPathRoot(fullPath))
         {
            error = "It isn't the full path of a file or a folder.";

            return null;
         }

         // A home is its user's own, and what holds the homes can't be hidden as a whole
         var homes = LibraryPaths.Normalize(settings.CurrentValue.Users.HomeRoot);

         if (homes is not null && (LibraryPaths.IsWithin(fullPath, homes) || LibraryPaths.IsWithin(homes, fullPath)))
         {
            error = "Nothing of the home folders can be hidden.";

            return null;
         }

         return fullPath;
      }

      // GET: /api/restrictions
      [HttpGet]
      [Produces("application/json")]
      public IActionResult Get()
      {
         if (!Enabled) return Disabled();

         return Ok(restrictions.All.Select(Describe));
      }

      // GET: /api/restrictions/item?path=
      /// <summary>What's set on a path, and on the folders it's in, which hide it as well.</summary>
      [HttpGet("item")]
      [Produces("application/json")]
      public IActionResult Item([FromQuery] string? path)
      {
         if (!Enabled) return Disabled();

         var fullPath = Validate(path, out var error);

         if (fullPath is null) return BadRequest(new { message = error });

         var own = restrictions.Of(fullPath);

         return Ok(new
         {
            Path = fullPath,
            Users = own?.Users ?? [],
            Roles = own?.Roles ?? [],
            Inherited = restrictions.Above(fullPath).Select(Describe),
         });
      }

      // PUT: /api/restrictions/item?path=
      /// <summary>Sets whom a path is hidden from, in place of whom it was. Nobody shows it to all again.</summary>
      [HttpPut("item")]
      [Produces("application/json")]
      public async Task<IActionResult> Put([FromQuery] string? path, [FromBody] Hidden hidden)
      {
         if (!Enabled) return Disabled();

         var fullPath = Validate(path, out var error);

         if (fullPath is null) return BadRequest(new { message = error });

         var ids = (hidden.Users ?? []).Distinct(StringComparer.Ordinal).ToList();
         var roles = (hidden.Roles ?? []).Distinct(StringComparer.Ordinal).ToList();

         // The admins are the ones who hide things, and could show them to themselves again anyway
         if (roles.Any(role => role != UserRoles.User)) return BadRequest(new { message = "Things are hidden from the User role alone." });

         foreach (var id in ids)
         {
            var user = users.Get(id);

            if (user is null) return BadRequest(new { message = "There's no such user." });
            if (user.IsAdmin) return BadRequest(new { message = $"Nothing is hidden from an admin: {user.Username}." });

            // Nothing is ever taken out of the library there was before the users
            if (user.Core is null) return BadRequest(new { message = $"Nothing is hidden from the one who has the original library: {user.Username}." });
         }

         if ((ids.Count > 0 || roles.Count > 0) && !Directory.Exists(fullPath) && !System.IO.File.Exists(fullPath))
         {
            return NotFound(new { message = "File or folder not found." });
         }

         if (!await service.SetAsync(fullPath, ids, roles))
         {
            return Problem(title: "Not Hidden Yet", detail: "It's set, but it couldn't be taken out of every library right now. The next scan of those takes it out.", statusCode: 503);
         }

         var own = restrictions.Of(fullPath);

         return Ok(new
         {
            Path = fullPath,
            Users = own?.Users ?? [],
            Roles = own?.Roles ?? [],
            Inherited = restrictions.Above(fullPath).Select(Describe),
         });
      }

      // DELETE: /api/restrictions/item?path=
      [HttpDelete("item")]
      [Produces("application/json")]
      public async Task<IActionResult> Delete([FromQuery] string? path)
      {
         if (!Enabled) return Disabled();

         var fullPath = (path is not null && Path.IsPathRooted(path)) ? LibraryPaths.Normalize(path) : null;

         if (fullPath is null || restrictions.Of(fullPath) is null) return NotFound(new { message = "Nothing is set on it." });

         await service.SetAsync(fullPath, [], []);

         return NoContent();
      }
   }
}
