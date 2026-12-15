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

      // The files being downloaded to, by their full path, and the pages being downloaded, by their
      // address, each claimed by one download at a time
      private readonly ConcurrentDictionary<string, byte> _files = new(StringComparer.Ordinal);
      private readonly ConcurrentDictionary<string, byte> _pages = new(StringComparer.Ordinal);

      [GeneratedRegex(@"\[download\]\s+([\d\.]+)% of")]
      private static partial Regex ProgressRegex();

      [GeneratedRegex(@"\[download\]\s+Destination:\s+(.+)")]
      private static partial Regex FileNameRegex();

      [GeneratedRegex(@"\[Merger\] Merging formats into \"".*\/(.+)\""")]
      private static partial Regex MergingFileNameRegex();

      [GeneratedRegex(@"\[MoveFiles\] Moving file \"".*\/(.+)\"" to \"".*\/(.+)\""")]
      private static partial Regex MovingFileNameRegex();

      [GeneratedRegex(@"ERROR:\s*(?:\[\w+\])?\s*(.+)")]
      private static partial Regex ErrorRegex();

      // The downloads that can be cancelled, each as it's tracked
      private readonly ConcurrentDictionary<Tracking, byte> _trackings = new();

      /// <summary>
      /// A download told of for the whole of it, which its owner can cancel until it's disposed of.
      /// </summary>
      public sealed class Tracking : IDisposable
      {
         private readonly CancellationTokenSource _cancellation = new();
         private readonly Lock _lock = new();
         private bool _sealed;
         private Action? _end;

         internal Tracking(string owner, string key, Action end)
         {
            Owner = owner;
            Key = key;
            _end = end;
         }

         internal string Owner { get; }

         internal string Key { get; }

         /// <summary>Cancelled when its owner cancels the download.</summary>
         public CancellationToken Token => _cancellation.Token;

         /// <summary>Cancels it, unless it can't be any longer.</summary>
         internal bool Cancel()
         {
            lock (_lock)
            {
               if (_sealed) return false;

               try { _cancellation.Cancel(); } catch (ObjectDisposedException) { /* it's over already */ }

               return true;
            }
         }

         /// <summary>
         /// Has it no longer be cancelled, such as once its file has arrived and is being added to the
         /// library, which isn't stopped half-way. False when it was cancelled before.
         /// </summary>
         public bool Seal()
         {
            lock (_lock)
            {
               if (_cancellation.IsCancellationRequested) return false;

               _sealed = true;

               return true;
            }
         }

         public void Dispose()
         {
            if (Interlocked.Exchange(ref _end, null) is not { } end) return;

            end();
            _cancellation.Dispose();
         }
      }

      public Tracking Track(string owner, string url, string path)
      {
         var key = path + url;

         // How an earlier attempt ended isn't how this one does
         _outcomes.TryRemove(OutcomeKey(owner, url, path), out _);

         Tracking? tracking = null;

         tracking = new Tracking(owner, key, () => _trackings.TryRemove(tracking!, out _));

         _trackings.TryAdd(tracking, 0);

         return tracking;
      }

      /// <summary>How a download ended, as its owner is told when the page that started it lost its progress.</summary>
      /// <param name="State">One of <see cref="Succeeded"/>, <see cref="Skipped"/>, <see cref="Failed"/> or <see cref="Cancelled"/>.</param>
      /// <param name="Reason">Why it failed.</param>
      /// <param name="Name">The name of the file it's in the library as, when it succeeded or was skipped.</param>
      /// <param name="Path">The folder of that file.</param>
      /// <param name="FullPath">That file.</param>
      /// <param name="EndedAt">When it ended, for a page to tell it from how an earlier attempt ended.</param>
      public record Outcome(string State, string? Reason = null, string? Name = null, string? Path = null, string? FullPath = null, DateTime? EndedAt = null)
      {
         public const string Succeeded = "succeeded";
         public const string Skipped = "skipped";
         public const string Failed = "failed";
         public const string Cancelled = "cancelled";
      }

      /// <summary>How long it's remembered how a download ended.</summary>
      internal static readonly TimeSpan OutcomeLifetime = TimeSpan.FromDays(1);

      /// <summary>How many outcomes are remembered at most, the oldest let go of first.</summary>
      internal const int MaxOutcomes = 10000;

      private readonly ConcurrentDictionary<string, (Outcome Outcome, DateTime At)> _outcomes = new(StringComparer.Ordinal);

      private static string OutcomeKey(string owner, string url, string path) => owner + "\n" + path + url;

      public void Remember(string owner, string url, string path, Outcome outcome)
      {
         var now = DateTime.UtcNow;

         _outcomes[OutcomeKey(owner, url, path)] = (outcome with { EndedAt = now }, now);

         foreach (var stale in _outcomes.Where(entry => now - entry.Value.At > OutcomeLifetime).Select(entry => entry.Key).ToList())
         {
            _outcomes.TryRemove(stale, out _);
         }

         if (_outcomes.Count > MaxOutcomes)
         {
            foreach (var oldest in _outcomes.OrderBy(entry => entry.Value.At).Take(_outcomes.Count - MaxOutcomes).Select(entry => entry.Key).ToList())
            {
               _outcomes.TryRemove(oldest, out _);
            }
         }
      }

      public Outcome? Recall(string owner, string url, string path)
      {
         return _outcomes.TryGetValue(OutcomeKey(owner, url, path), out var entry) && (DateTime.UtcNow - entry.At <= OutcomeLifetime) ? entry.Outcome : null;
      }

      /// <summary>The owner's downloads of the URL into the path that are going on, which are several when it's downloaded again.</summary>
      private IEnumerable<Tracking> Trackings(string owner, string url, string path)
      {
         var key = path + url;

         return _trackings.Keys.Where(tracking => tracking.Owner == owner && tracking.Key == key);
      }

      /// <summary>Whether a download of the owner's of the URL into the path is going on.</summary>
      public bool Running(string owner, string url, string path) => Trackings(owner, url, path).Any();

      public enum Cancellation
      {
         /// <summary>None of the owner's downloads is of the URL into the path.</summary>
         NotFound,
         /// <summary>It was cancelled.</summary>
         Cancelled,
         /// <summary>Its file is being added to the library, which isn't stopped half-way.</summary>
         TooLate,
      }

      public Cancellation Cancel(string owner, string url, string path)
      {
         var result = Cancellation.NotFound;

         foreach (var tracking in Trackings(owner, url, path))
         {
            if (tracking.Cancel()) result = Cancellation.Cancelled;
            else if (result == Cancellation.NotFound) result = Cancellation.TooLate;
         }

         if (result == Cancellation.Cancelled) _logger.LogInformation("Download Cancelled: {}, Into: {}", url, path);

         return result;
      }

      public bool IsFileClaimed(string fullPath) => _files.ContainsKey(FileKey(fullPath));

      public IDisposable? ClaimFile(string fullPath) => Claim(_files, FileKey(fullPath));

      // The same file however its path is spelt, such as with a doubled separator, and whatever the
      // case or the composition of its letters, which are one file to many a file system: Windows, a
      // Mac or a network share. Where they're two, the one is merely kept from the other's name for
      // as long as that's being written to.
      internal static string FileKey(string fullPath) => Path.GetFullPath(fullPath).Normalize(NormalizationForm.FormC).ToUpperInvariant();

      public IDisposable? ClaimPage(string owner, string url) => Claim(_pages, owner + "\n" + url);

      private static IDisposable? Claim(ConcurrentDictionary<string, byte> claims, string key)
      {
         return claims.TryAdd(key, 0) ? new Release(() => claims.TryRemove(key, out _)) : null;
      }

      /// <summary>Runs its action once, when it's disposed of.</summary>
      private sealed class Release(Action action) : IDisposable
      {
         private Action? _action = action;

         public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
      }

      /// <summary>
      /// What's known of a URL before it's downloaded: the address of its page as the site has it,
      /// which is the same for a short link or one with a start time or a tracking parameter added
      /// as for the page itself, and the name of the file it's downloaded to.
      /// </summary>
      public record MediaInfo(string? WebpageUrl, string? FileName);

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

      /// <summary>
      /// What runs yt-dlp on a URL, or null when it's not to run. Its argv is a list, not one joined
      /// string: the url and each argument, such as the destination path or the output template,
      /// reach yt-dlp as a single argument whatever characters they hold, and '--' ends the options
      /// so a caller-chosen path or url can't add further ones. No configuration is read but what's
      /// set here: yt-dlp would otherwise take one out of the folder it downloads to, which is where
      /// a user puts their files.
      /// </summary>
      /// <param name="arguments">What it's told ahead of the admin-configured options.</param>
      private ProcessStartInfo? YtDlp(string url, params string[] arguments)
      {
         ProcessStartInfo processStartInfo = new()
         {
            FileName = Tools.Executable(_settings.CurrentValue.YtDlp.Path, "yt-dlp"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
         };

         processStartInfo.ArgumentList.Add("--ignore-config");
         foreach (var argument in arguments) processStartInfo.ArgumentList.Add(argument);
         foreach (var option in Options(_settings.CurrentValue.YtDlp.Options)) processStartInfo.ArgumentList.Add(option);
         if (!ThroughEgressProxy(processStartInfo)) return null;
         processStartInfo.ArgumentList.Add("--");
         processStartInfo.ArgumentList.Add(url);

         return processStartInfo;
      }

      /// <summary>
      /// Read what yt-dlp prints of a URL, the address of its page and the name of its file on a line
      /// each. A URL of several, such as a playlist, has neither, as it isn't one file to name or to
      /// find in the library.
      /// </summary>
      /// <param name="output">What yt-dlp has printed.</param>
      public static MediaInfo ParseMediaInfo(string output)
      {
         string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

         if (lines.Length != 2) return new MediaInfo(null, null);

         return new MediaInfo(lines[0], lines[1]);
      }

      public async Task<MediaInfo?> GetMediaInfoAsync(string url, string template = "%(title)s.%(ext)s", CancellationToken cancellationToken = default)
      {
         cancellationToken.ThrowIfCancellationRequested();

         if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("URL cannot be null or empty.", nameof(url));

         if (YtDlp(url, "--print", "webpage_url", "--print", "filename", "-o", template) is not { } processStartInfo) return null;

         using Process process = new() { StartInfo = processStartInfo };
         process.Start();

         _logger.LogTrace("{FileName} {Arguments}", process.StartInfo.FileName, string.Join(" ", process.StartInfo.ArgumentList));

         // The look-up is bounded: a URL that never answers can't hold a process forever. The deadline
         // is an upper bound against a hung process, generous enough for a slow site or a long playlist.
         using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
         deadline.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.CurrentValue.YtDlp.LookupTimeoutSeconds)));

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
            KillTree(process, url);

            // Cancelled by its owner rather than given up on
            cancellationToken.ThrowIfCancellationRequested();

            _logger.LogWarning("Gave Up Looking Up: {}, After {} s", url, _settings.CurrentValue.YtDlp.LookupTimeoutSeconds);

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

      public async Task<string?> DownloadMediaFileAsync(string url, string path, IProgress<string>? progress = null, string template = "%(title)s.%(ext)s", CancellationToken cancellationToken = default)
      {
         cancellationToken.ThrowIfCancellationRequested();

         if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("URL cannot be null or empty.", nameof(url));
         if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path cannot be null or empty.", nameof(path));

         // Each download is put together in a folder of its own: two of the same name, such as the same
         // video from two addresses, would otherwise write the same fragment files and break each other.
         string temp = Path.Combine("/tmp", $"arcadeia-{Guid.NewGuid():N}");

         if (YtDlp(url, "-o", template, "--paths", path, "--paths", $"temp:{temp}", "--fixup", "force") is not { } processStartInfo) return null;

         string fileName = string.Empty;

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

            return fileName;
         }

         process.OutputDataReceived += (sender, e) => fileName = ProcessOutput(e.Data) ?? fileName;

         _logger.LogTrace("{FileName} {Arguments}", process.StartInfo.FileName, string.Join(" ", process.StartInfo.ArgumentList));

         // The download is bounded too, but generously: a large file is slow. On the deadline the
         // process tree is killed. The request may already have been abandoned by its caller; the
         // download is deliberately not cancelled with it, so a reloaded page can ask after it.
         using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
         deadline.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.CurrentValue.YtDlp.DownloadTimeoutSeconds)));

         try
         {
            Directory.CreateDirectory(temp);
            process.Start();
            process.BeginOutputReadLine();
         }
         catch
         {
            // It never ran (a missing or non-executable yt-dlp)
            await RemoveTempAsync(temp).ConfigureAwait(false);

            throw;
         }

         try
         {
            string error = await process.StandardError.ReadToEndAsync(deadline.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);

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
            KillTree(process, url);

            // What it started is given the time to end, so nothing writes to its folder as it's removed
            await WaitForExitAsync(process).ConfigureAwait(false);

            // Cancelled by its owner rather than given up on
            cancellationToken.ThrowIfCancellationRequested();

            _logger.LogWarning("Gave Up Downloading URL: {}, After {} s", url, _settings.CurrentValue.YtDlp.DownloadTimeoutSeconds);

            return null;
         }
         finally
         {
            await RemoveTempAsync(temp).ConfigureAwait(false);
         }
      }

      /// <summary>Removes what's left of a download's own temporary folder, such as its fragments after a failure.</summary>
      /// <remarks>
      /// Tried a few times, as what a killed download had started, such as ffmpeg, may still be
      /// writing to it for a moment.
      /// </remarks>
      internal async Task RemoveTempAsync(string temp)
      {
         for (int attempt = 1; ; attempt++)
         {
            try
            {
               if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);

               // Removed while it was still being written to, it's there again
               if (!Directory.Exists(temp)) return;

               if (attempt >= RemoveTempAttempts) throw new IOException("It's still being written to.");
            }
            catch (Exception e) when (attempt >= RemoveTempAttempts)
            {
               _logger.LogWarning("Could Not Remove The Temporary Folder: {}, Because: {}", temp, e.Message);

               return;
            }
            catch (Exception e)
            {
               _logger.LogDebug("Could Not Remove The Temporary Folder Yet: {}, Because: {}", temp, e.Message);
            }

            await Task.Delay(RemoveTempInterval).ConfigureAwait(false);
         }
      }

      /// <summary>How many times the temporary folder of a download is tried to be removed, and how long apart.</summary>
      internal const int RemoveTempAttempts = 5;
      internal static readonly TimeSpan RemoveTempInterval = TimeSpan.FromMilliseconds(500);

      /// <summary>How long a killed download and what it started are given to end.</summary>
      private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);

      /// <summary>
      /// Waits for a killed process to end, and for what it started to let go of its output, but not
      /// for long: it's the temporary folder being removed that's tried again should they linger.
      /// </summary>
      private async Task WaitForExitAsync(Process process)
      {
         try
         {
            using var timeout = new CancellationTokenSource(ExitTimeout);

            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
         }
         catch (Exception e)
         {
            _logger.LogDebug("The Download Process Did Not End In Time: {}", e.Message);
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

