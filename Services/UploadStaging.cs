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

using System.Collections.Concurrent;

namespace Arcadeia.Services
{
   /// <summary>
   /// Where an upload or a URL download is put together in the folder it's to go to before it's moved
   /// to its name there: a hidden file or folder named by a GUID, which the scanner leaves alone
   /// while it's in use and removes once it's been left behind, e.g. by a restart.
   /// </summary>
   internal static class UploadStaging
   {
      /// <summary>
      /// How long one is left alone after it was last written to, whether it's known to be in use or
      /// not: a day past the longest a URL download may take, as one reached by another path than it
      /// was made at isn't known to be in use.
      /// </summary>
      /// <param name="downloadTimeoutSeconds">How long a URL download may take, look-up included.</param>
      internal static TimeSpan MaxAge(long downloadTimeoutSeconds = 0) => TimeSpan.FromDays(1) + TimeSpan.FromSeconds(Math.Max(0, downloadTimeoutSeconds));

      // The ones in use, by their full path
      private static readonly ConcurrentDictionary<string, byte> _live = new(StringComparer.Ordinal);

      /// <summary>The path of a new one in a folder, which is in use until what's returned with it is disposed of.</summary>
      internal static IDisposable Create(string folder, out string path)
      {
         var created = path = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".upload");
         var key = Path.GetFullPath(created);

         _live.TryAdd(key, 0);

         return new Release(() => _live.TryRemove(key, out _));
      }

      /// <summary>Whether a file or a folder is named as one.</summary>
      internal static bool IsName(string name) =>
         name.Length == 40 && name[0] == '.' && name.EndsWith(".upload", StringComparison.Ordinal) &&
         Guid.TryParseExact(name.Substring(1, 32), "N", out _);

      /// <summary>Whether a path is one or is in one.</summary>
      internal static bool Contains(string path) =>
         path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(IsName);

      /// <summary>The one a path is or is in, or null when it's in none.</summary>
      internal static string? Root(string path)
      {
         for (string? current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
         {
            // the outermost of them, should one ever be in another
            if (IsName(Path.GetFileName(current)) && !Contains(Path.GetDirectoryName(current) ?? string.Empty)) return current;
         }

         return null;
      }

      /// <summary>
      /// Whether one was left behind: it's not in use, it's a file or a folder itself rather than a
      /// link to one, and it hasn't been written to for long.
      /// </summary>
      internal static bool IsOrphan(string root, DateTime now, TimeSpan maxAge)
      {
         if (!IsName(Path.GetFileName(root)) || _live.ContainsKey(Path.GetFullPath(root))) return false;

         FileSystemInfo info = Directory.Exists(root) ? new DirectoryInfo(root) : new FileInfo(root);

         if (!info.Exists || (info.LinkTarget != null)) return false;

         return (now - info.LastWriteTimeUtc) > maxAge;
      }

      /// <summary>Removes the ones left behind among those given, telling of each.</summary>
      internal static int Sweep(IEnumerable<string> roots, TimeSpan maxAge, ILogger logger)
      {
         int removed = 0;

         foreach (var root in roots.Distinct(StringComparer.Ordinal))
         {
            try
            {
               if (!IsOrphan(root, DateTime.UtcNow, maxAge)) continue;

               if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
               else File.Delete(root);

               removed++;

               logger.LogInformation("Removed What An Upload Left Behind: {}", root);
            }
            catch (Exception ex)
            {
               logger.LogWarning("Failed To Remove What An Upload Left Behind: {}, Because: {}", root, ex.Message);
            }
         }

         return removed;
      }

      /// <summary>
      /// Leaves out the files that are in one, keeping each of those they're in to be swept once
      /// the files have all been gone through.
      /// </summary>
      /// <param name="found">The ones the files left out are in, added to as the files are gone through.</param>
      internal static IEnumerable<FileInfo> Without(IEnumerable<FileInfo> files, ConcurrentDictionary<string, byte> found)
      {
         foreach (var file in files)
         {
            if (Root(file.FullName) is { } root) found.TryAdd(root, 0);
            else yield return file;
         }
      }

      private sealed class Release(Action action) : IDisposable
      {
         private Action? _action = action;

         public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
      }
   }
}
