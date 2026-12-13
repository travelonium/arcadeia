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

      /// <summary>The most links one path is followed through before it's taken for a loop.</summary>
      private const int MaxLinkHops = 40;

      /// <summary>
      /// Where a path leads once every symbolic link along it, at any level, is followed to its
      /// target: the real file or folder the system would open. A link lets its target stand in a
      /// folder it isn't really in, so the lexical full path isn't enough to tell what a path
      /// belongs to; this is tested as well. A component that isn't there yet (an upload or a new
      /// folder) is kept as it's written, since it can hold no link. It returns null, so the caller
      /// fails closed, when a link can't be read or the path turns back on itself.
      /// </summary>
      public static string? ResolveLinks(string? path)
      {
         var current = Normalize(path);

         if (current is null) return null;

         for (var hops = 0; hops <= MaxLinkHops; )
         {
            var root = Path.GetPathRoot(current) ?? "";
            var segments = current[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            var built = root;
            var followed = false;

            for (var index = 0; index < segments.Length; index++)
            {
               built = Path.Combine(built, segments[index]);

               string? linkTarget;

               try
               {
                  // LinkTarget reads the link itself, not where it points, so a link is seen even
                  // when its target is missing; a real file or folder gives null here.
                  linkTarget = new DirectoryInfo(built).LinkTarget ?? new FileInfo(built).LinkTarget;
               }
               catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
               {
                  return null;
               }

               if (linkTarget is null)
               {
                  // Not a link. If it isn't there at all, nothing below it can be a link either, so
                  // this component and the rest are kept as written; otherwise it's a real folder
                  // and we go deeper.
                  if (!File.Exists(built) && !Directory.Exists(built))
                  {
                     var rest = segments[(index + 1)..];

                     return Normalize(rest.Length == 0 ? built : Path.Combine([built, .. rest]));
                  }

                  continue;
               }

               // A link: put its target (resolved against the link's own folder when it's relative)
               // in its place, keep what came after it, and start again so a target that is itself
               // reached through a link is followed too.
               var parent = Path.GetDirectoryName(built) ?? root;
               var absolute = Path.IsPathRooted(linkTarget) ? linkTarget : Path.Combine(parent, linkTarget);
               var remainder = segments[(index + 1)..];
               var next = Normalize(remainder.Length == 0 ? absolute : Path.Combine([absolute, .. remainder]));

               if (next is null) return null;

               current = next;
               followed = true;
               hops++;
               break;
            }

            if (!followed) return current;
         }

         // More hops than allowed: the links lead in a circle (or close enough), so fail closed.
         return null;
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

         if (!Within(fullPath)) return false;

         // A symbolic link along the path can make its target stand in a folder it isn't really in,
         // so the lexical test above isn't enough. When the path leads somewhere else through a
         // link, test where it really leads too, against the folders resolved the same way (a
         // library folder may itself be reached through a link). A link that stays inside the
         // library still passes; one that reaches out, into a hidden path or another home, doesn't.
         var resolved = LibraryPaths.ResolveLinks(path);

         if (resolved is null) return false;

         return resolved == fullPath || Within(resolved, resolve: true);
      }

      /// <summary>
      /// Whether a full path is in a library folder, past every hidden path, and not in another
      /// user's home. With <paramref name="resolve"/> the folders, hidden paths and homes are
      /// followed through their own links first, so both sides are compared the same way.
      /// </summary>
      private bool Within(string fullPath, bool resolve = false)
      {
         string? Through(string? folder) => resolve ? LibraryPaths.ResolveLinks(folder) : folder;

         if (!All.Any(folder => LibraryPaths.IsWithin(fullPath, Through(folder)))) return false;

         foreach (var hidden in Hidden)
         {
            if (LibraryPaths.IsWithinWhateverTheCase(fullPath, Through(hidden))) return false;
         }

         // Normalized either way, so a root set with a trailing separator or relatively still equals the full path
         var homeRoot = LibraryPaths.Normalize(Through(HomeRoot));

         if (homeRoot is not null && LibraryPaths.IsWithin(fullPath, homeRoot) && homeRoot != fullPath)
         {
            var home = Through(Home);

            return home is not null && LibraryPaths.IsWithin(fullPath, home);
         }

         return true;
      }

      /// <summary>Whether a path is in the home of the user.</summary>
      public bool IsHome(string? path)
      {
         var fullPath = LibraryPaths.Normalize(path);

         if (!(fullPath is not null && Home is not null && LibraryPaths.IsWithin(fullPath, Home))) return false;

         // A link in the home that points at an assigned folder outside it would pass the test
         // above, so follow it and keep only what really stays in the home.
         var resolved = LibraryPaths.ResolveLinks(path);

         if (resolved is null) return false;

         if (resolved == fullPath) return true;

         var home = LibraryPaths.ResolveLinks(Home);

         return home is not null && LibraryPaths.IsWithin(resolved, home);
      }
   }
}
