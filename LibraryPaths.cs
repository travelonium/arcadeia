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

namespace Arcadeia
{
   /// <summary>
   /// Tells whether a path is in one of the folders of a library, whatever it's written like.
   /// It's the one check everything that takes a path of a client goes through.
   /// </summary>
   public static class LibraryPaths
   {
      /// <summary>The full path without a separator at its end, or null of what isn't a path.</summary>
      public static string? Normalize(string? path)
      {
         if (string.IsNullOrWhiteSpace(path)) return null;

         try
         {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
         }
         catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
         {
            return null;
         }
      }

      /// <summary>Whether a full path is a folder or in it, which is past a separator: /Network2 is not in /Network.</summary>
      public static bool IsWithin(string fullPath, string? folder) => IsWithin(fullPath, folder, StringComparison.Ordinal);

      /// <summary>
      /// Whether a full path is a folder or in it, whatever its letters are, small or capital. It's
      /// how what's hidden is told: a disk that takes the two for one would otherwise let it be
      /// reached by another spelling, and hiding a little more is the safe way to be wrong.
      /// </summary>
      public static bool IsWithinWhateverTheCase(string fullPath, string? folder) => IsWithin(fullPath, folder, StringComparison.OrdinalIgnoreCase);

      private static bool IsWithin(string fullPath, string? folder, StringComparison comparison)
      {
         var root = Normalize(folder);

         if (root is null) return false;

         return fullPath.Equals(root, comparison) ||
                fullPath.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, comparison);
      }

      /// <summary>
      /// The full path of what was asked for when it's one of the folders or in one of them. It's
      /// of the very letters of those, small and capital, as the entries of the index are found by them.
      /// </summary>
      /// <returns>The full path without a separator at its end, or null when it's in none of them.</returns>
      public static string? Resolve(string? path, IEnumerable<string> folders)
      {
         var fullPath = Normalize(path);

         if (fullPath is null) return null;

         return folders.Any(folder => IsWithin(fullPath, folder)) ? fullPath : null;
      }
   }

   /// <summary>
   /// The folders of a library as they are at the moment: they follow the settings and what the
   /// admins assign to its user.
   /// </summary>
   /// <param name="Owner">The id of the user the library is of, or null when it's nobody's.</param>
   /// <param name="Home">The home folder of the user, which is theirs alone to change.</param>
   /// <param name="HomeRoot">The folder the homes of all the users are in.</param>
   /// <param name="Scanned">The folders that are scanned from time to time.</param>
   /// <param name="Watched">The folders that are watched for changes, and scanned as well.</param>
   public record LibraryFolders(string? Owner, string? Home, string? HomeRoot, IReadOnlyList<string> Scanned, IReadOnlyList<string> Watched)
   {
      /// <summary>The files and folders in those that an admin has hidden from the user, which aren't in the library.</summary>
      public IReadOnlyList<string> Hidden { get; init; } = [];

      public static readonly LibraryFolders None = new(null, null, null, [], []);

      /// <summary>All the folders of the library.</summary>
      public IReadOnlyList<string> All => [.. Scanned.Concat(Watched).Distinct(StringComparer.Ordinal)];

      /// <summary>
      /// Whether a path is in the library: in one of its folders, not hidden from its user, and
      /// not in the home of another user even when one of its folders holds the homes.
      /// </summary>
      public bool Contains(string? path)
      {
         var fullPath = LibraryPaths.Resolve(path, All);

         if (fullPath is null) return false;

         foreach (var hidden in Hidden)
         {
            if (LibraryPaths.IsWithinWhateverTheCase(fullPath, hidden)) return false;
         }

         if (HomeRoot is not null && LibraryPaths.IsWithin(fullPath, HomeRoot) && LibraryPaths.Normalize(HomeRoot) != fullPath)
         {
            return Home is not null && LibraryPaths.IsWithin(fullPath, Home);
         }

         return true;
      }

      /// <summary>Whether a path is in the home of the user.</summary>
      public bool IsHome(string? path)
      {
         var fullPath = LibraryPaths.Normalize(path);

         return fullPath is not null && Home is not null && LibraryPaths.IsWithin(fullPath, Home);
      }
   }
}
