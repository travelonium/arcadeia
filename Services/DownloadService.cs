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

using System.Diagnostics;
using Arcadeia.Configuration;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;

namespace Arcadeia.Services
{
   public partial class DownloadService(IOptionsMonitor<Settings> settings, ILogger<DownloadService> logger, Security.EgressProxy? egress = null) : IDownloadService
   {
      private readonly Security.EgressProxy? _egress = egress;

      private readonly ILogger<DownloadService> _logger = logger;

      private readonly IOptionsMonitor<Settings> _settings = settings;

      private readonly ConcurrentDictionary<string, bool> _downloading = new();

      [GeneratedRegex(@"\[download\]\s+([\d\.]+)% of")]
      private static partial Regex ProgressRegex();

      [GeneratedRegex(@"\[download\]\s+Destination:\s+(.+)")]
      private static partial Regex FileNameRegex();

      [GeneratedRegex(@"\[Merger\] Merging formats into \"".*\/(.+)\""")]
      private static partial Regex MergingFileNameRegex();

      [GeneratedRegex(@"\[MoveFiles\] Moving file \"".*\/(.+)\"" to \"".*\/(.+)\""")]
      private static partial Regex MovingFileNameRegex();

      [GeneratedRegex(@"\[download\] .*\/(.+) has already been downloaded")]
      private static partial Regex AlreadyDownloadedRegex();

      [GeneratedRegex(@"ERROR:\s*(?:\[\w+\])?\s*(.+)")]
      private static partial Regex ErrorRegex();

      public class FileAlreadyDownloadedException : Exception
      {
         public FileAlreadyDownloadedException() : base() { }

         public FileAlreadyDownloadedException(string message) : base(message) { }

         public FileAlreadyDownloadedException(string message, Exception innerException) : base(message, innerException) { }
      }

      public bool Downloading(string url, string path)
      {
         return _downloading.ContainsKey(path + url);
      }

      /// <summary>
      /// What's known of a URL before it's downloaded: the address of its page as the site has it,
      /// which is the same for a short link or one with a start time or a tracking parameter added
      /// as for the page itself, and the name of the file it's downloaded to.
      /// </summary>
      public record MediaInfo(string? WebpageUrl, string? FileName);

      /// <summary>
      /// Read what yt-dlp prints of a URL, the address of its page and the name of its file on a line
      /// each. A URL of several, such as a playlist, has neither, as it isn't one file to name or to
      /// find in the library.
      /// </summary>
      /// <summary>
      /// The admin-configured yt-dlp options as argv tokens, each option (and its value) its own
      /// entry, so they can be added to ProcessStartInfo.ArgumentList. These are an admin setting,
      /// not something an ordinary caller supplies.
      /// </summary>
      private static IEnumerable<string> Options(IEnumerable<string> options)
      {
         // Split each configured entry into tokens on whitespace, keeping a double-quoted span (its
         // quotes removed) as one token, so a value with a space such as --add-header "X: a b" stays
         // a single argument, as it did when these were one joined, shell-tokenised string.
         foreach (var entry in options)
         {
            if (string.IsNullOrWhiteSpace(entry)) continue;

            var token = new StringBuilder();
            bool quoted = false, started = false;

            foreach (var c in entry)
            {
               if (c == '"') { quoted = !quoted; started = true; }
               else if (char.IsWhiteSpace(c) && !quoted)
               {
                  if (started) { yield return token.ToString(); token.Clear(); started = false; }
               }
               else { token.Append(c); started = true; }
            }

            if (started) yield return token.ToString();
         }
      }

      /// <summary>
      /// Sends yt-dlp, and the ffmpeg it starts for a stream or a merge, through the egress proxy,
      /// which refuses every connection to the server's own network: the URL a user gives is checked
      /// up front, but what it redirects to or the media its page points at is only known as it's
      /// fetched. It's added after the configured options so it's the proxy that's used.
      /// </summary>
      /// <returns>False when yt-dlp is not to run, because the proxy it's to go through isn't running.</returns>
      private bool ThroughEgressProxy(ProcessStartInfo processStartInfo)
      {
         var ytDlp = _settings.CurrentValue.YtDlp;

         if (ytDlp.AllowPrivateNetworkTargets || _egress is null) return true;

         // An operator's own proxy is kept, and with it the job of what may be reached through it
         if (Options(ytDlp.Options).Any(option => option == "--proxy" || option.StartsWith("--proxy=", StringComparison.Ordinal)))
         {
            _logger.LogWarning("YtDlp.Options Sets A Proxy, So Downloads Don't Go Through The Egress Proxy And Its Address Checks.");

            return true;
         }

         var address = _egress.Address;

         if (address is null)
         {
            _logger.LogError("The Egress Proxy Isn't Running, So yt-dlp Isn't Run.");

            return false;
         }

         var proxy = address.GetLeftPart(UriPartial.Authority);

         processStartInfo.ArgumentList.Add("--proxy");
         processStartInfo.ArgumentList.Add(proxy);

         // For what yt-dlp starts that reads the environment rather than its --proxy
         foreach (var name in new[] { "HTTP_PROXY", "http_proxy", "HTTPS_PROXY", "https_proxy", "ALL_PROXY", "all_proxy" })
         {
            processStartInfo.Environment[name] = proxy;
         }

         processStartInfo.Environment.Remove("NO_PROXY");
         processStartInfo.Environment.Remove("no_proxy");

         return true;
      }

      /// <param name="output">What yt-dlp has printed.</param>
      public static MediaInfo ParseMediaInfo(string output)
      {
         string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

         if (lines.Length != 2) return new MediaInfo(null, null);

         return new MediaInfo(lines[0], lines[1]);
      }

      public async Task<MediaInfo?> GetMediaInfoAsync(string url, string template = "%(title)s.%(ext)s")
      {
         if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("URL cannot be null or empty.", nameof(url));

         string executable = Tools.Executable(_settings.CurrentValue.YtDlp.Path, "yt-dlp");

         ProcessStartInfo processStartInfo = new()
         {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
         };

         // Build argv as a list, not one joined string: the url reaches yt-dlp as a single argument
         // after '--' whatever characters it holds, so it can't end its own quoting and turn into
         // further options. The template is one argument too.
         processStartInfo.ArgumentList.Add("--ignore-config");
         processStartInfo.ArgumentList.Add("--print");
         processStartInfo.ArgumentList.Add("webpage_url");
         processStartInfo.ArgumentList.Add("--print");
         processStartInfo.ArgumentList.Add("filename");
         processStartInfo.ArgumentList.Add("-o");
         processStartInfo.ArgumentList.Add(template);
         foreach (var option in Options(_settings.CurrentValue.YtDlp.Options)) processStartInfo.ArgumentList.Add(option);
         if (!ThroughEgressProxy(processStartInfo)) return null;
         processStartInfo.ArgumentList.Add("--");
         processStartInfo.ArgumentList.Add(url);

         using Process process = new() { StartInfo = processStartInfo };
         process.Start();

         _logger.LogTrace("{FileName} {Arguments}", process.StartInfo.FileName, string.Join(" ", process.StartInfo.ArgumentList));

         // The look-up is bounded: a URL that never answers can't hold a process forever. The deadline
         // is an upper bound against a hung process, generous enough for a slow site or a long playlist.
         using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1, _settings.CurrentValue.YtDlp.LookupTimeoutSeconds)));

         // Both pipes are drained at once: reading one to the end before the other can deadlock if the
         // process fills the one not being read while it waits for the one that is.
         Task<string> outputTask = process.StandardOutput.ReadToEndAsync(deadline.Token);
         Task<string> errorTask = process.StandardError.ReadToEndAsync(deadline.Token);

         try
         {
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
         }
         catch (OperationCanceledException)
         {
            _logger.LogWarning("Gave Up Looking Up: {}, After {} s", url, _settings.CurrentValue.YtDlp.LookupTimeoutSeconds);

            KillTree(process, url);

            return null;
         }

         string output = await outputTask.ConfigureAwait(false);
         string error = await errorTask.ConfigureAwait(false);

         if (process.ExitCode != 0)
         {
            _logger.LogError("Failed To Look Up: {}, Exit Code: {}", url, process.ExitCode);

            if (!string.IsNullOrEmpty(error)) _logger.LogDebug("{}", error);

            return null;
         }

         return ParseMediaInfo(output);
      }

      public async Task<string?> DownloadMediaFileAsync(string url, string path, IProgress<string>? progress = null, string template = "%(title)s.%(ext)s", bool overwrite = false)
      {
         if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("URL cannot be null or empty.", nameof(url));
         if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path cannot be null or empty.", nameof(path));

         string executable = Tools.Executable(_settings.CurrentValue.YtDlp.Path, "yt-dlp");

         ProcessStartInfo processStartInfo = new()
         {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            UseShellExecute = false,
            CreateNoWindow = true
         };

         // Build argv as a list, not one joined string: the url, the destination path and the output
         // template each reach yt-dlp as a single argument whatever characters they hold, and '--'
         // ends the options so a caller-chosen path or url can't add further ones. No configuration
         // is read but what's set here: yt-dlp would otherwise take one out of the folder it
         // downloads to, which is where a user puts their files.
         processStartInfo.ArgumentList.Add("--ignore-config");
         processStartInfo.ArgumentList.Add("-o");
         processStartInfo.ArgumentList.Add(template);
         processStartInfo.ArgumentList.Add("--paths");
         processStartInfo.ArgumentList.Add(path);
         processStartInfo.ArgumentList.Add("--paths");
         processStartInfo.ArgumentList.Add("temp:/tmp");
         if (overwrite) processStartInfo.ArgumentList.Add("--force-overwrites");
         processStartInfo.ArgumentList.Add("--fixup");
         processStartInfo.ArgumentList.Add("force");
         foreach (var option in Options(_settings.CurrentValue.YtDlp.Options)) processStartInfo.ArgumentList.Add(option);
         if (!ThroughEgressProxy(processStartInfo)) return null;
         processStartInfo.ArgumentList.Add("--");
         processStartInfo.ArgumentList.Add(url);

         string fileName = string.Empty;
         TaskCompletionSource tcs = new();

         using Process process = new() { StartInfo = processStartInfo };

         string? ProcessOutput(string? data)
         {
            string? fileName = null;

            if (string.IsNullOrEmpty(data)) return fileName;

            _logger.LogTrace("{}", data);

            Match match = ProgressRegex().Match(data);
            if (match.Success && double.TryParse(match.Groups[1].Value, out double percentage))
            {
               progress?.Report($"Downloading: {percentage / 100.0:0.000}\n");
            }
            else if ((match = FileNameRegex().Match(data)).Success)
            {
               fileName = match.Groups[1].Value;
               progress?.Report($"Downloading: {fileName}\n");
            }
            else if ((match = MergingFileNameRegex().Match(data)).Success)
            {
               fileName = match.Groups[1].Value;
               progress?.Report($"Merging: {fileName}\n");
            }
            else if ((match = MovingFileNameRegex().Match(data)).Success)
            {
               fileName = match.Groups[2].Value;
               progress?.Report($"Moving: {fileName}\n");
            }
            else if ((match = ErrorRegex().Match(data)).Success)
            {
               string error = match.Groups[1].Value;
               progress?.Report($"Error: {error}\n");
            }
            else if ((match = AlreadyDownloadedRegex().Match(data)).Success)
            {
               fileName = match.Groups[1].Value;
               throw new FileAlreadyDownloadedException("Media file has already been downloaded.");
            }

            return fileName;
         }

         process.OutputDataReceived += (sender, e) =>
         {
            try
            {
               fileName = ProcessOutput(e.Data) ?? fileName;
            }
            catch (Exception ex)
            {
               tcs.TrySetException(ex);
            }
         };

         _logger.LogTrace("{FileName} {Arguments}", process.StartInfo.FileName, string.Join(" ", process.StartInfo.ArgumentList));

         // The download is bounded too, but generously: a large file is slow. On the deadline the
         // process tree is killed. The request may already have been abandoned by its caller; the
         // download is deliberately not cancelled with it, so a reloaded page can rejoin it (the HEAD
         // status reads _downloading), but it must still be removed from there however this ends.
         using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1, _settings.CurrentValue.YtDlp.DownloadTimeoutSeconds)));

         _downloading.TryAdd(path + url, true);

         try
         {
            process.Start();
            process.BeginOutputReadLine();
         }
         catch
         {
            // It never ran (a missing or non-executable yt-dlp), so it isn't downloading either
            _downloading.TryRemove(path + url, out _);

            throw;
         }

         try
         {
            string error = await process.StandardError.ReadToEndAsync(deadline.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);

            // Check if an exception was set and have the captured exception thrown
            if (tcs.Task.IsFaulted) await tcs.Task;

            if (process.ExitCode != 0)
            {
               _logger.LogError("Failed To Download URL: {Url}, Exit Code: {ExitCode}", url, process.ExitCode);

               if (!string.IsNullOrEmpty(error))
               {
                  foreach (var line in error.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                  {
                     ProcessOutput(line);
                  }
               }

               return null;
            }

            return Path.Combine(path, fileName);
         }
         catch (OperationCanceledException)
         {
            _logger.LogWarning("Gave Up Downloading URL: {}, After {} s", url, _settings.CurrentValue.YtDlp.DownloadTimeoutSeconds);

            KillTree(process, url);

            return null;
         }
         finally
         {
            _downloading.TryRemove(path + url, out _);
         }
      }

      /// <summary>Kills a yt-dlp process and everything it started (it spawns ffmpeg and more).</summary>
      private void KillTree(Process process, string url)
      {
         try
         {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
         }
         catch (Exception e)
         {
            _logger.LogDebug("Could Not Kill The Download Process Of: {}, Because: {}", url, e.Message);
         }
      }

      public Task StartAsync(CancellationToken cancellationToken)
      {
         _logger.LogInformation("Download Service Started.");

         return Task.CompletedTask;
      }

      public Task StopAsync(CancellationToken cancellationToken)
      {
         _logger.LogInformation("Download Service Stopped.");

         return Task.CompletedTask;
      }
   }
}

