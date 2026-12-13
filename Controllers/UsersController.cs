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
using Arcadeia.Services;
using Arcadeia.Solr;
using Arcadeia.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Arcadeia.Controllers
{
   /// <summary>
   /// The users as the admins manage them. Each has a library of their own: a Solr core, a home
   /// folder, and the folders an admin assigns to them.
   /// </summary>
   [ApiController]
   [Route("api/[controller]")]
   [Authorize(Policy = Access.Admin)]
   public class UsersController(IUserStore users,
                                IMediaLibraryProvider libraries,
                                IScannerService scanner,
                                HubConnections connections,
                                IRestrictionStore restrictions,
                                RestrictionService restricted,
                                IOptionsMonitor<Settings> settings,
                                ILogger<UsersController> logger) : Controller
   {
      private bool Enabled => settings.CurrentValue.Security.Authentication.Enabled;

      public record NewUser(string? Username, string? Password, string? Role, string? Nickname = null, bool ReuseExistingHome = false);

      public record UserChanges(string? Role, bool? Disabled, List<string>? Folders, string? Nickname = null);

      public record NewPassword(string? Password);

      private IActionResult Disabled() => NotFound(new { message = "The authentication is disabled." });

      private object Describe(User user)
      {
         var library = libraries.For(user.Core);

         return new
         {
            user.Id,
            user.Username,
            user.Nickname,
            user.Role,
            user.Disabled,
            user.Folders,
            user.Created,
            user.Picture,
            Home = libraries.HomeOf(user),
            // The one who has the library there was before the users, which is never removed
            Default = user.Core is null,
            // Whether the library is there: it isn't when its core couldn't be opened
            Available = library is not null,
            Self = user.Id == User.Id(),
         };
      }

      /// <summary>
      /// The folders as they're to be assigned: each is a folder that's there, by its full path,
      /// and none is a home or the folder the homes are in, as a home is of its user alone.
      /// </summary>
      private List<string>? Validate(IEnumerable<string> folders, out string? error)
      {
         var result = new List<string>();
         var homes = LibraryPaths.Normalize(settings.CurrentValue.Users.HomeRoot);

         foreach (var folder in folders)
         {
            var fullPath = Path.IsPathRooted(folder) ? LibraryPaths.Normalize(folder) : null;

            if (fullPath is null)
            {
               error = $"{folder} isn't the full path of a folder.";
               return null;
            }

            // That of a mount may be assigned while what it's of can't be reached
            bool mount = settings.CurrentValue.Mounts.Any(mount => LibraryPaths.Normalize(mount.Folder) == fullPath);

            if (!mount && !Directory.Exists(fullPath))
            {
               error = $"{fullPath} isn't there.";
               return null;
            }

            if (homes is not null && (LibraryPaths.IsWithin(fullPath, homes) || LibraryPaths.IsWithin(homes, fullPath)))
            {
               error = $"{fullPath} holds or is one of the home folders of the users, which are theirs alone.";
               return null;
            }

            if (!result.Contains(fullPath)) result.Add(fullPath);
         }

         error = null;

         return result;
      }

      // GET: /api/users
      [HttpGet]
      [Produces("application/json")]
      public IActionResult Get()
      {
         if (!Enabled) return Disabled();

         return Ok(users.All.Select(Describe));
      }

      // POST: /api/users
      [HttpPost]
      [Produces("application/json")]
      public async Task<IActionResult> Post([FromBody] NewUser request, CancellationToken cancellationToken)
      {
         if (!Enabled) return Disabled();

         var username = Usernames.Normalize(request.Username);
         var role = request.Role ?? UserRoles.User;

         if (!Usernames.IsValid(username)) return BadRequest(new { message = Usernames.Rule });
         if (!Passwords.IsValid(request.Password)) return BadRequest(new { message = Passwords.Rule });
         if (!UserRoles.IsValid(role)) return BadRequest(new { message = "There's no such role." });

         var nickname = Nicknames.Normalize(request.Nickname);

         if (!Nicknames.IsValid(nickname)) return BadRequest(new { message = Nicknames.Rule });

         // A home folder is named after the username, which becomes free again once a user is deleted
         // while their home is left on the disk. Creating a user of that name would silently hand the
         // old home and everything in it to the new account. A deliberate reuse (for example recovering
         // after the user store was lost while the data remains) is allowed once it is acknowledged.
         var home = Path.Combine(settings.CurrentValue.Users.HomeRoot, username);

         // A taken name is said as such first, so the home of a live user is never offered for reuse
         // (Create still checks it, atomically, in case one is created in between).
         if (users.Find(username) is not null) return Conflict(new { message = "The username is taken." });

         if (!request.ReuseExistingHome && Directory.Exists(home) && Directory.EnumerateFileSystemEntries(home).Any())
         {
            return Conflict(new
            {
               code = "home-folder-exists",
               message = $"A home folder named \"{username}\" already exists and is not empty. Creating the user will give them that folder and everything in it. Confirm to reuse it."
            });
         }

         var user = users.Create(username, request.Password!, role, core: SolrCores.NewName());

         if (user is null) return Conflict(new { message = "The username is taken." });

         if (nickname is not null)
         {
            user.Nickname = nickname;
            users.Update(user);
         }

         try
         {
            await libraries.CreateAsync(user, cancellationToken);
         }
         catch (Exception e)
         {
            logger.LogError("Failed To Create The Library Of: {}, Because: {}", user.Username, e.Message);

            // There's no user without a library
            users.Delete(user.Id);

            return StatusCode(StatusCodes.Status502BadGateway, new { message = "The library of the user couldn't be created.", detail = e.Message });
         }

         scanner.Refresh();

         return Ok(Describe(user));
      }

      // PATCH: /api/users/{id}
      [HttpPatch("{id}")]
      [Produces("application/json")]
      public async Task<IActionResult> Patch(string id, [FromBody] UserChanges changes)
      {
         if (!Enabled) return Disabled();

         var user = users.Get(id);

         if (user is null) return NotFound(new { message = "There's no such user." });

         bool self = user.Id == User.Id();
         bool wasAdmin = user.IsAdmin && !user.Disabled;
         var before = user.Folders.ToList();

         if (changes.Role is not null)
         {
            if (!UserRoles.IsValid(changes.Role)) return BadRequest(new { message = "There's no such role." });

            user.Role = changes.Role;
         }

         if (changes.Disabled is not null)
         {
            if (self && changes.Disabled.Value) return BadRequest(new { message = "You can't disable your own account." });

            user.Disabled = changes.Disabled.Value;
         }

         // There's always an admin left to manage the rest
         if (wasAdmin && !(user.IsAdmin && !user.Disabled) && users.Admins <= 1)
         {
            return BadRequest(new { message = "There would be no admin left." });
         }

         // Nothing of it leaves it as it is, and an empty one takes it away
         if (changes.Nickname is not null)
         {
            var nickname = Nicknames.Normalize(changes.Nickname);

            if (!Nicknames.IsValid(nickname)) return BadRequest(new { message = Nicknames.Rule });

            user.Nickname = nickname;
         }

         if (changes.Folders is not null)
         {
            var folders = Validate(changes.Folders, out var error);

            if (folders is null) return BadRequest(new { message = error });

            user.Folders = folders;
         }

         // What's hidden from the users isn't from the admins, so it follows the role
         var hidden = restricted.Snapshot();

         if (!users.Update(user)) return NotFound(new { message = "There's no such user." });

         var updated = users.Get(id)!;

         if (changes.Role is not null) await restricted.ApplyAsync(hidden);

         // What was granted on what they were no longer holds
         if (updated.Stamp != user.Stamp) connections.Drop(id);

         var failed = new List<string>();

         if (changes.Folders is not null && libraries.For(updated.Core) is IMediaLibrary library)
         {
            // A folder that's no longer of the library is taken out of its index, and left on the disk.
            // The index delete can fail (a Solr error), and nothing sweeps a folder that's no longer
            // among the library's roots, so the caller is told when it didn't fully take, to retry.
            foreach (var folder in before.Except(updated.Folders).Where(folder => !library.Contains(folder)))
            {
               if (library.Index.DeleteUnder(folder))
               {
                  logger.LogInformation("Folder Taken Out Of The Library Of {}: {}", updated.Username, folder);
               }
               else
               {
                  failed.Add(folder);

                  logger.LogError("Failed To Take The Folder Out Of The Library Of {}: {}", updated.Username, folder);
               }
            }

            scanner.Refresh();

            foreach (var folder in updated.Folders.Except(before))
            {
               scanner.QueueScan(library, folder);
            }
         }

         if (failed.Count > 0)
         {
            // Keep the folders whose entries couldn't be taken out assigned to the user, so the index
            // still matches the assignment and a retry of this request actually re-attempts the delete
            // (otherwise the folder is already gone from the record and nothing would retry it).
            // Only the folders are written, so a change made to the account meanwhile isn't reverted.
            users.AddFolders(id, failed);

            return Problem(title: "Not Fully Taken Out",
                           detail: "The folder's entries couldn't all be taken out of the index right now, so it's kept assigned. Try again.",
                           statusCode: 503);
         }

         return Ok(Describe(updated));
      }

      // POST: /api/users/{id}/password
      /// <summary>Sets the password of a user, which signs them out everywhere.</summary>
      [HttpPost("{id}/password")]
      [Produces("application/json")]
      public IActionResult Password(string id, [FromBody] NewPassword request)
      {
         if (!Enabled) return Disabled();

         if (id == User.Id()) return BadRequest(new { message = "Change your own password from your account menu." });

         if (!Passwords.IsValid(request.Password)) return BadRequest(new { message = Passwords.Rule });

         if (users.SetPassword(id, request.Password!) is null) return NotFound(new { message = "There's no such user." });

         connections.Drop(id);

         return Ok();
      }

      // DELETE: /api/users/{id}
      /// <summary>
      /// Deletes a user and the index of their library. Their home folder and all there is in it
      /// are left where they are.
      /// </summary>
      [HttpDelete("{id}")]
      [Produces("application/json")]
      public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
      {
         if (!Enabled) return Disabled();

         var user = users.Get(id);

         if (user is null) return NotFound(new { message = "There's no such user." });

         if (user.Id == User.Id()) return BadRequest(new { message = "You can't delete your own account." });

         // The library there was before the users is never removed, and neither is who has it
         if (user.Core is null) return BadRequest(new { message = "This account has the original library, which is never removed. It can be disabled instead." });

         if (user.IsAdmin && !user.Disabled && users.Admins <= 1) return BadRequest(new { message = "There would be no admin left." });

         // Signed out first, and gone from the store, so that nothing of theirs is started anew
         users.Delete(user.Id);
         connections.Drop(user.Id);
         restrictions.RemoveUser(user.Id);

         try
         {
            await libraries.RemoveAsync(user, cancellationToken);
         }
         catch (Exception e)
         {
            logger.LogError("Failed To Remove The Library Of: {}, Because: {}", user.Username, e.Message);
         }

         scanner.Refresh();

         return Ok();
      }

      // GET: /api/users/{id}/picture
      [HttpGet("{id}/picture")]
      public IActionResult GetPicture(string id)
      {
         if (!Enabled) return Disabled();

         return AuthController.Picture(this, users.GetPicture(id));
      }

      // DELETE: /api/users/{id}/picture
      /// <summary>Removes the picture of a user, which is theirs to set and an admin's to take away.</summary>
      [HttpDelete("{id}/picture")]
      [Produces("application/json")]
      public IActionResult DeletePicture(string id)
      {
         if (!Enabled) return Disabled();

         var user = users.SetPicture(id, null);

         return user is null ? NotFound(new { message = "There's no such user." }) : Ok(Describe(user));
      }
   }
}
