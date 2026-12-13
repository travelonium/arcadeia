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

using Arcadeia.Users;

namespace Arcadeia.Services
{
   /// <summary>
   /// Makes the libraries follow what's hidden from their users: what has come to be hidden from
   /// one is taken out of their index, and what no longer is gets scanned into it again. Nothing
   /// is ever done to the disk, nor to the index of anyone it isn't hidden from.
   /// </summary>
   public class RestrictionService(IRestrictionStore restrictions,
                                   IUserStore users,
                                   IMediaLibraryProvider libraries,
                                   IScannerService scanner,
                                   NotificationService notifications,
                                   ILogger<RestrictionService> logger)
   {
      /// <summary>What's hidden from each user at the moment, by their id.</summary>
      public IReadOnlyDictionary<string, IReadOnlyList<string>> Snapshot()
      {
         var snapshot = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

         foreach (var user in users.All)
         {
            if (LibraryOf(user) is IMediaLibrary library) snapshot[user.Id] = library.Folders.Hidden;
         }

         return snapshot;
      }

      /// <summary>
      /// The library of a user that things can be hidden in, which the one there was before the
      /// users never is: nothing is taken out of that for being hidden.
      /// </summary>
      private IMediaLibrary? LibraryOf(User user)
      {
         if (user.Core is null) return null;

         var library = libraries.For(user.Core);

         return ReferenceEquals(library, libraries.Default) ? null : library;
      }

      /// <summary>
      /// Makes the libraries what they're to be after a change, given what was hidden before it.
      /// </summary>
      /// <returns>
      /// Whether all that's hidden has been taken out. What couldn't be is taken out by the next
      /// scan of its library.
      /// </returns>
      public async Task<bool> ApplyAsync(IReadOnlyDictionary<string, IReadOnlyList<string>> before)
      {
         bool applied = true;

         foreach (var user in users.All)
         {
            if (LibraryOf(user) is not IMediaLibrary library) continue;

            var was = before.TryGetValue(user.Id, out var paths) ? paths : [];
            var now = library.Folders.Hidden;

            var hidden = now.Except(was, StringComparer.Ordinal).ToList();
            var shown = was.Except(now, StringComparer.Ordinal).ToList();

            if (hidden.Count == 0 && shown.Count == 0) continue;

            foreach (var path in hidden)
            {
               if (library.Index.DeleteAt(path))
               {
                  logger.LogInformation("Hidden From {}: {}", user.Username, path);
               }
               else
               {
                  applied = false;

                  logger.LogError("Failed To Take Out Of The Library Of {}: {}", user.Username, path);
               }
            }

            foreach (var path in shown)
            {
               // It may be hidden still by what's set on a folder it's in, or not be of their folders at all
               if (library.Contains(path) && scanner.QueueScan(library, path))
               {
                  logger.LogInformation("No Longer Hidden From {}: {}", user.Username, path);
               }
            }

            try
            {
               await notifications.RefreshAsync(user.Id, "/");
            }
            catch (Exception e)
            {
               logger.LogDebug("Failed To Tell {} To Refresh, Because: {}", user.Username, e.Message);
            }
         }

         // A user whose library isn't open has it taken out by the scan it's opened with
         return applied;
      }

      /// <summary>Sets whom a path is hidden from and makes the libraries follow.</summary>
      public async Task<bool> SetAsync(string path, IEnumerable<string> hiddenFromUsers, IEnumerable<string> hiddenFromRoles)
      {
         var before = Snapshot();

         restrictions.Set(path, hiddenFromUsers, hiddenFromRoles);

         return await ApplyAsync(before);
      }

      /// <summary>Carries what's set on what has been renamed or moved along with it.</summary>
      public async Task<bool> MoveAsync(string from, string to)
      {
         var before = Snapshot();

         restrictions.Move(from, to);

         return await ApplyAsync(before);
      }
   }
}
