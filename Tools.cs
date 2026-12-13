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

using System.Text;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Arcadeia
{
   /// <summary>
   /// The tools the application runs, such as FFmpeg and yt-dlp: where the executable of each is
   /// and of which version it is.
   /// </summary>
   public static partial class Tools
   {
      private const int TimeoutMilliseconds = 15000;

      [GeneratedRegex(@"version\s+v?(\S+)", RegexOptions.IgnoreCase)]
      private static partial Regex LabelledVersionRegex();

      [GeneratedRegex(@"v?(\d+(?:\.\d+)+\S*)")]
      private static partial Regex NumericVersionRegex();

      [GeneratedRegex(@"\d+(?:\.\d+)*")]
      private static partial Regex NumbersRegex();

      /// <summary>
      /// The directory the tools updated by the application are kept in, which are the ones run
      /// unless a path is configured, or null when there's none.
      /// </summary>
      public static string? Directory { get; set; }

      /// <summary>
      /// The executable of a tool: the one in the configured path when there's one, or else the
      /// one updated by the application when there's one, or else the one that's found on the PATH.
      /// </summary>
      /// <param name="path">The configured path of the directory the tool is in, if any.</param>
      /// <param name="name">The name of the tool without an extension, such as ffmpeg.</param>
      public static string Executable(string? path, string name) => Executable(path, Directory, name);

      public static string Executable(string? path, string? directory, string name)
      {
         string file = name + Platform.Extension.Executable;

         if (!string.IsNullOrEmpty(path)) return Path.Combine(path, file);

         if (!string.IsNullOrEmpty(directory))
         {
            string updated = Path.Combine(directory, file);

            if (File.Exists(updated)) return updated;
         }

         return file;
      }

      /// <summary>
      /// Quotes one command-line argument so it survives <see cref="ProcessStartInfo.Arguments"/> as
      /// exactly one argument whatever it holds — spaces, double quotes or backslashes — and can't end
      /// its own quoting to add further arguments. It mirrors the rules .NET uses to build Arguments
      /// from ArgumentList and to parse it back into argv (the same on Linux as on Windows), and always
      /// wraps the value in quotes, so an ordinary path with no special character reads exactly as a
      /// plain "path" did before.
      /// </summary>
      public static string Quote(string argument)
      {
         var builder = new StringBuilder();

         builder.Append('"');

         int i = 0;

         while (i < argument.Length)
         {
            char c = argument[i++];

            if (c == '\\')
            {
               int backslashes = 1;

               while (i < argument.Length && argument[i] == '\\')
               {
                  i++;
                  backslashes++;
               }

               if (i == argument.Length)
               {
                  // At the end, double the backslashes so the closing quote stays the delimiter.
                  builder.Append('\\', backslashes * 2);
               }
               else if (argument[i] == '"')
               {
                  // Double the backslashes and escape the quote they precede.
                  builder.Append('\\', backslashes * 2 + 1);
                  builder.Append('"');
                  i++;
               }
               else
               {
                  // Backslashes not before a quote are literal.
                  builder.Append('\\', backslashes);
               }
            }
            else if (c == '"')
            {
               builder.Append('\\');
               builder.Append('"');
            }
            else
            {
               builder.Append(c);
            }
         }

         builder.Append('"');

         return builder.ToString();
      }

      /// <summary>
      /// Asks an executable of its version, which is null when it isn't there, doesn't run or
      /// doesn't tell.
      /// </summary>
      public static async Task<string?> Version(string executable, string argument, ILogger? logger = null)
      {
         try
         {
            using Process process = new()
            {
               StartInfo = new ProcessStartInfo
               {
                  FileName = executable,
                  Arguments = argument,
                  RedirectStandardOutput = true,
                  RedirectStandardError = true,
                  UseShellExecute = false,
                  CreateNoWindow = true
               }
            };

            process.Start();

            using var cancellation = new CancellationTokenSource(TimeoutMilliseconds);
            var output = process.StandardOutput.ReadToEndAsync(cancellation.Token);
            var error = process.StandardError.ReadToEndAsync(cancellation.Token);

            try
            {
               await process.WaitForExitAsync(cancellation.Token);
            }
            catch (OperationCanceledException)
            {
               process.Kill(true);
               logger?.LogWarning("Version Check Timeout: {FileName} {Arguments}", executable, argument);
               return null;
            }

            // the standard error may hold diagnostics with numbers of their own, so it's only a fallback
            return ParseVersion(await output) ?? ParseVersion(await error);
         }
         catch (Exception e)
         {
            logger?.LogDebug("Version Check Failed: {FileName} {Arguments}, Because: {Message}", executable, argument, e.Message);
            return null;
         }
      }

      public static string? ParseVersion(string output)
      {
         foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
         {
            var match = LabelledVersionRegex().Match(line);
            if (!match.Success) match = NumericVersionRegex().Match(line);
            if (match.Success) return match.Groups[1].Value;
         }

         return null;
      }

      /// <summary>
      /// Compares two versions by their numbers, so that 2026.12.06 is 2026.12.6, n8.1.1-static
      /// is 8.1.1 and 9.1 is 9.1.0. A version without a number is older than any with one.
      /// </summary>
      /// <returns>Less than zero when the first is older, more when it's newer, zero when neither.</returns>
      public static int CompareVersions(string? first, string? second)
      {
         long[] a = Numbers(first), b = Numbers(second);

         for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
         {
            int result = (i < a.Length ? a[i] : 0).CompareTo(i < b.Length ? b[i] : 0);
            if (result != 0) return result;
         }

         return a.Length == 0 == (b.Length == 0) ? 0 : a.Length == 0 ? -1 : 1;
      }

      private static long[] Numbers(string? version)
      {
         var match = NumbersRegex().Match(version ?? "");

         return match.Success ? [.. match.Value.Split('.').Select(x => long.TryParse(x, out var number) ? number : 0)] : [];
      }
   }
}
