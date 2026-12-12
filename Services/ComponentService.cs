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

using System.Text.Json;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using Arcadeia.Configuration;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;

namespace Arcadeia.Services
{
   /// <summary>
   /// Looks for newer versions of the tools the application runs and updates the ones it can.
   /// An update is downloaded from where the tool of the image comes from, checked against the
   /// checksum published of it, run once to see that it does, and kept in a directory of its own
   /// beside the thumbnails database, where it outlives the container. The tool of the image is
   /// never written over, and is the one that's run again once it's the newer one.
   /// </summary>
   public partial class ComponentService : IComponentService
   {
      /// <summary>What's known of a newer version of a component.</summary>
      /// <param name="Latest">The latest version there is of it, null when that isn't known.</param>
      /// <param name="Available">Whether the latest version is newer than the one in use.</param>
      /// <param name="Updatable">Whether it can be updated by the application.</param>
      /// <param name="Updating">Whether it's being updated.</param>
      /// <param name="Progress">How far its update is, from 0 to 1, while it's being updated.</param>
      /// <param name="Error">Why its last update failed, if it has.</param>
      public record Status(string? Latest, bool Available, bool Updatable, bool Updating, double? Progress, string? Error);

      /// <summary>What came of asking for a component to be updated.</summary>
      public enum Start
      {
         Started,
         NotFound,
         NotUpdatable,
         Busy,
      }

      /// <summary>A version of a component and the tag its files are published by.</summary>
      public record Release(string Version, string Tag);

      /// <summary>A layer of an image, which is an archive of the files it adds.</summary>
      public record Layer(string Digest, long Size, string MediaType);

      private sealed class Component
      {
         public required string Name { get; init; }

         /// <summary>The executables it's made of, of which the first one tells its version.</summary>
         public required string[] Executables { get; init; }

         public required string Argument { get; init; }

         /// <summary>The configured path of its directory, which is left alone when there's one.</summary>
         public required Func<Settings, string?> Path { get; init; }

         /// <summary>Asks for its latest release, or null when that isn't looked for.</summary>
         public Func<CancellationToken, Task<Release?>>? Latest { get; init; }

         /// <summary>
         /// Downloads the executables of a release into a directory, by their names, or null when
         /// it can't be updated in here.
         /// </summary>
         public Func<Release, string, IProgress<double>, CancellationToken, Task>? Download { get; init; }

         /// <summary>What's to follow an update, if anything.</summary>
         public Action? Updated { get; init; }

         public Release? Release;
         public DateTime Checked = DateTime.MinValue;
         public bool Failed;
         public volatile bool Updating;
         public double? Progress;
         public string? Error;
      }

      private const string GitHub = "https://api.github.com/repos";

      private const string Registry = "https://registry-1.docker.io/v2";

      private const string RegistryToken = "https://auth.docker.io/token?service=registry.docker.io&scope=repository:{0}:pull";

      // the image FFmpeg is taken of as the application's own is built, see the Dockerfile
      private const string FFmpegRepository = "mwader/static-ffmpeg";

      private const string YtDlpRepository = "yt-dlp/yt-dlp";

      private const string WhisperRepository = "ggml-org/whisper.cpp";

      private static readonly string[] Manifests =
      [
         "application/vnd.oci.image.index.v1+json",
         "application/vnd.docker.distribution.manifest.list.v2+json",
         "application/vnd.oci.image.manifest.v1+json",
         "application/vnd.docker.distribution.manifest.v2+json",
      ];

      // the latest versions are asked for no more often than this, as the ones asked allow for a few an hour
      private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

      private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(15);

      private static readonly TimeSpan UpdateTimeout = TimeSpan.FromMinutes(30);

      [GeneratedRegex(@"^(\d+(?:\.\d+)+)(?:-(\d+))?$")]
      private static partial Regex FFmpegTagRegex();

      private readonly IOptionsMonitor<Settings> _settings;

      private readonly IHttpClientFactory _factory;

      private readonly ILogger<ComponentService> _logger;

      private readonly CancellationToken _stopping;

      private readonly Component[] _components;

      private readonly SemaphoreSlim _checking = new(1, 1);

      private readonly object _lock = new();

      // the versions in use as they were last asked for, until an update changes them
      private volatile Dictionary<string, string?>? _versions;

      private volatile int _generation;

      /// <summary>The operating system and the architecture the tools are to be of.</summary>
      public (OSPlatform OS, Architecture Architecture) Host { get; init; } = (
         RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? OSPlatform.Windows : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? OSPlatform.OSX : OSPlatform.Linux,
         RuntimeInformation.ProcessArchitecture
      );

      /// <summary>The directory the updated tools are kept in, beside the thumbnails database.</summary>
      public string Directory => Path.GetFullPath(Path.Combine(_settings.CurrentValue.Thumbnails.Database.Path, "tools"));

      public ComponentService(IOptionsMonitor<Settings> settings, IHttpClientFactory factory, ILogger<ComponentService> logger, IHostApplicationLifetime lifetime)
      {
         _settings = settings;
         _factory = factory;
         _logger = logger;
         _stopping = lifetime.ApplicationStopping;
         _components =
         [
            new Component
            {
               Name = "FFmpeg",
               Executables = ["ffmpeg", "ffprobe"],
               Argument = "-version",
               Path = x => x.FFmpeg.Path,
               Latest = LatestFFmpeg,
               Download = DownloadFFmpeg,
               // what the settings show of its codecs and its hardware acceleration is of the one before
               Updated = Controllers.SettingsController.Reset,
            },
            new Component
            {
               Name = "yt-dlp",
               Executables = ["yt-dlp"],
               Argument = "--version",
               Path = x => x.YtDlp.Path,
               Latest = token => LatestOfGitHub(YtDlpRepository, token),
               Download = DownloadYtDlp,
            },
            new Component
            {
               // it's built of its source as the image is, so a newer one only comes with a newer image
               Name = "whisper.cpp",
               Executables = ["whisper-cli"],
               Argument = "--version",
               Path = x => x.Transcription.Path,
               Latest = token => LatestOfGitHub(WhisperRepository, token),
            },
         ];
      }

      public Task StartAsync(CancellationToken cancellationToken)
      {
         Tools.Directory = Directory;

         // an update that the image has caught up with, or that doesn't run in it, gives way to the one of the image
         _ = Task.Run(async () =>
         {
            foreach (var component in _components)
            {
               try
               {
                  if (await Cleanup(Directory, component.Executables, component.Argument, _logger))
                  {
                     Changed(component);
                  }
               }
               catch (Exception e)
               {
                  _logger.LogWarning("Failed To Clean Up {Name}, Because: {Message}", component.Name, e.Message);
               }
            }
         }, cancellationToken);

         return Task.CompletedTask;
      }

      public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

      public async Task<Dictionary<string, string?>> Versions()
      {
         int generation = _generation;

         var versions = await Task.WhenAll(_components.Select(Version));
         var result = _components.Zip(versions).ToDictionary(x => x.First.Name, x => x.Second);

         lock (_lock)
         {
            // unless a tool has changed since they were asked for
            if (generation == _generation) _versions = result;
         }

         return result;
      }

      public async Task<Dictionary<string, Status>> Updates()
      {
         await Check();

         // where each is at comes first, so that one that's told to be done is told of its new version
         var states = _components.Where(x => x.Latest is not null).Select(x => (Component: x, x.Updating, x.Progress, x.Error)).ToArray();

         Dictionary<string, string?> versions;
         int generation;

         do
         {
            generation = _generation;

            // the ones last asked for, as this is asked over and over while a component is being updated
            versions = _versions ?? await Versions();
         }
         while (generation != _generation);

         return states.ToDictionary(x => x.Component.Name, x =>
         {
            string? latest = x.Component.Release?.Version;
            string? version = versions[x.Component.Name];
            bool available = latest is not null && version is not null && Tools.CompareVersions(latest, version) > 0;

            return new Status(latest, available, Updatable(x.Component), x.Updating, x.Progress, x.Error);
         });
      }

      // the versions in use are asked for anew, as a tool has changed
      private void Changed(Component component)
      {
         lock (_lock)
         {
            _generation++;
            _versions = null;
         }

         component.Updated?.Invoke();
      }

      public Start Update(string name)
      {
         var component = _components.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

         if (component is null) return Start.NotFound;

         if (!Updatable(component)) return Start.NotUpdatable;

         lock (_lock)
         {
            // one at a time, as an update is a download of tens of megabytes
            if (_components.Any(x => x.Updating)) return Start.Busy;

            component.Error = null;
            component.Progress = 0;
            component.Updating = true;
         }

         _ = Task.Run(() => Update(component));

         return Start.Started;
      }

      private Task<string?> Version(Component component)
      {
         string executable = Tools.Executable(component.Path(_settings.CurrentValue), Directory, component.Executables[0]);

         return Tools.Version(executable, component.Argument, _logger);
      }

      private bool Updatable(Component component)
      {
         var settings = _settings.CurrentValue;

         return component.Download is not null
             && Supported(component)
             // a tool of a configured path is whoever has configured it to look after
             && string.IsNullOrEmpty(component.Path(settings))
             && !settings.Security.Settings.ReadOnly;
      }

      private bool Supported(Component component) => component.Name switch
      {
         "FFmpeg" => FFmpegArchitecture(Host.OS, Host.Architecture) is not null,
         "yt-dlp" => YtDlpAsset(Host.OS, Host.Architecture) is not null,
         _ => false,
      };

      /// <summary>
      /// Asks for the latest release of each component that hasn't been asked for lately, which
      /// is null of the ones that fail to tell.
      /// </summary>
      private async Task Check()
      {
         await _checking.WaitAsync();

         try
         {
            var now = DateTime.UtcNow;

            await Task.WhenAll(_components.Where(x => x.Latest is not null && now - x.Checked >= (x.Failed ? RetryInterval : CheckInterval)).Select(async component =>
            {
               try
               {
                  using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
                  cancellation.CancelAfter(TimeSpan.FromSeconds(10));

                  var release = await component.Latest!(cancellation.Token);

                  component.Release = release ?? component.Release;
                  component.Failed = release is null;
               }
               catch (Exception e)
               {
                  _logger.LogDebug("Failed To Look For The Latest {Name}, Because: {Message}", component.Name, e.Message);
                  component.Failed = true;
               }

               component.Checked = now;
            }));
         }
         finally
         {
            _checking.Release();
         }
      }

      private async Task Update(Component component)
      {
         string directory = Directory;
         string download = Path.Combine(directory, "download");

         try
         {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
            cancellation.CancelAfter(UpdateTimeout);

            var release = await component.Latest!(cancellation.Token) ?? throw new InvalidOperationException("The latest version is unknown.");

            component.Release = release;

            _logger.LogInformation("Updating {Name} To {Version}...", component.Name, release.Version);

            System.IO.Directory.CreateDirectory(download);

            await component.Download!(release, download, new Progress(x => component.Progress = x), cancellation.Token);

            // each is to run, as it wouldn't when it's of another platform, before any takes the place of the one in use
            foreach (var executable in component.Executables.Select(x => x + Platform.Extension.Executable))
            {
               string file = Path.Combine(download, executable);

               if (!OperatingSystem.IsWindows())
               {
                  File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                             UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                             UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
               }

               if (await Tools.Version(file, component.Argument, _logger) is null)
               {
                  throw new InvalidOperationException($"The downloaded {executable} doesn't run.");
               }
            }

            foreach (var executable in component.Executables.Select(x => x + Platform.Extension.Executable))
            {
               File.Move(Path.Combine(download, executable), Path.Combine(directory, executable), true);
            }

            Changed(component);

            _logger.LogInformation("Updated {Name} To {Version}.", component.Name, release.Version);
         }
         catch (Exception e)
         {
            _logger.LogWarning("Failed To Update {Name}, Because: {Message}", component.Name, e.Message);

            component.Error = e is OperationCanceledException ? "The update took too long." : e.Message;
         }
         finally
         {
            try
            {
               if (System.IO.Directory.Exists(download)) System.IO.Directory.Delete(download, true);
            }
            catch (Exception e)
            {
               _logger.LogDebug("Failed To Remove {Directory}, Because: {Message}", download, e.Message);
            }

            component.Progress = null;
            component.Updating = false;
         }
      }

      // reports as it's told, rather than on the context it's made in as Progress<T> does
      private sealed class Progress(Action<double> handler) : IProgress<double>
      {
         public void Report(double value) => handler(Math.Clamp(value, 0, 1));
      }

      #region Cleanup

      /// <summary>
      /// Whether an updated tool is to give way to the one the image has: it doesn't run, or the
      /// one of the image is as new or newer, as it is once the image is.
      /// </summary>
      /// <param name="updated">The version of the updated one, null when it doesn't run.</param>
      /// <param name="bundled">The version of the one on the PATH, null when there's none.</param>
      public static bool Stale(string? updated, string? bundled)
      {
         return updated is null || (bundled is not null && Tools.CompareVersions(bundled, updated) >= 0);
      }

      /// <summary>
      /// Removes the updated executables of a component out of a directory when they're stale, or
      /// when only some of them are there.
      /// </summary>
      /// <returns>Whether they were removed.</returns>
      public static async Task<bool> Cleanup(string directory, string[] executables, string argument, ILogger? logger = null)
      {
         var names = executables.Select(x => x + Platform.Extension.Executable).ToArray();
         var files = names.Select(x => Path.Combine(directory, x)).Where(File.Exists).ToArray();

         if (files.Length == 0) return false;

         if (files.Length == names.Length)
         {
            string? updated = await Tools.Version(files[0], argument, logger);
            string? bundled = await Tools.Version(names[0], argument, logger);

            if (!Stale(updated, bundled)) return false;

            logger?.LogInformation("Removing The Updated {Name} {Updated} For {Bundled}", names[0], updated ?? "That Doesn't Run", bundled ?? "None");
         }

         foreach (var file in files) File.Delete(file);

         return true;
      }

      #endregion

      #region GitHub

      private HttpClient Client()
      {
         var client = _factory.CreateClient();

         // GitHub turns away whoever doesn't name itself
         client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Arcadeia", null));

         return client;
      }

      private async Task<Release?> LatestOfGitHub(string repository, CancellationToken cancellationToken)
      {
         using var client = Client();

         string? tag = ParseReleaseTag(await client.GetStringAsync($"{GitHub}/{repository}/releases/latest", cancellationToken));

         return tag is null ? null : new Release(tag.TrimStart('v'), tag);
      }

      /// <summary>Reads the tag of a release out of what GitHub tells of it, as JSON.</summary>
      public static string? ParseReleaseTag(string json)
      {
         try
         {
            using var document = JsonDocument.Parse(json);

            return document.RootElement.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null;
         }
         catch (JsonException)
         {
            return null;
         }
      }

      #endregion

      #region yt-dlp

      /// <summary>
      /// The file yt-dlp is released as for an operating system and an architecture, which runs on
      /// its own and has what it depends on within, or null when there's none.
      /// </summary>
      public static string? YtDlpAsset(OSPlatform os, Architecture architecture)
      {
         if (os == OSPlatform.Linux) return architecture switch
         {
            Architecture.X64 => "yt-dlp_linux",
            Architecture.Arm64 => "yt-dlp_linux_aarch64",
            _ => null,
         };

         if (os == OSPlatform.OSX) return "yt-dlp_macos";

         if (os == OSPlatform.Windows) return architecture switch
         {
            Architecture.X64 => "yt-dlp.exe",
            Architecture.Arm64 => "yt-dlp_arm64.exe",
            _ => null,
         };

         return null;
      }

      /// <summary>Finds the SHA-256 of a file among the lines of checksums a release has.</summary>
      public static string? ParseChecksum(string checksums, string file)
      {
         foreach (var line in checksums.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
         {
            var columns = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (columns.Length == 2 && columns[1].TrimStart('*') == file) return columns[0].ToLowerInvariant();
         }

         return null;
      }

      private async Task DownloadYtDlp(Release release, string directory, IProgress<double> progress, CancellationToken cancellationToken)
      {
         string asset = YtDlpAsset(Host.OS, Host.Architecture) ?? throw new PlatformNotSupportedException();
         string url = $"https://github.com/{YtDlpRepository}/releases/download/{release.Tag}";

         using var client = Client();

         string expected = ParseChecksum(await client.GetStringAsync($"{url}/SHA2-256SUMS", cancellationToken), asset)
                           ?? throw new InvalidOperationException($"The release has no checksum of {asset}.");

         using var response = await client.GetAsync($"{url}/{asset}", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
         response.EnsureSuccessStatusCode();

         using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
         long? length = response.Content.Headers.ContentLength;

         await using (var source = new HashingStream(await response.Content.ReadAsStreamAsync(cancellationToken), hash, x => { if (length > 0) progress.Report((double)x / length.Value); }))
         await using (var target = File.Create(Path.Combine(directory, "yt-dlp" + Platform.Extension.Executable)))
         {
            await source.CopyToAsync(target, cancellationToken);
         }

         Verify(hash, expected, asset);
      }

      #endregion

      #region FFmpeg

      /// <summary>The architecture, as images name it, FFmpeg can be updated for, or null.</summary>
      public static string? FFmpegArchitecture(OSPlatform os, Architecture architecture)
      {
         if (os != OSPlatform.Linux) return null;

         return architecture switch
         {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            _ => null,
         };
      }

      /// <summary>
      /// Picks the latest release out of the tags of the image of FFmpeg, which are versions such
      /// as 9.1, with a number after a dash when one was built again, such as 9.1-1, and with an
      /// architecture or a word after one when they aren't a release for every architecture.
      /// </summary>
      public static Release? LatestFFmpegTag(IEnumerable<string> tags)
      {
         Release? latest = null;
         int build = 0;

         foreach (var tag in tags)
         {
            var match = FFmpegTagRegex().Match(tag);
            if (!match.Success) continue;

            string version = match.Groups[1].Value;
            int number = match.Groups[2].Success && int.TryParse(match.Groups[2].Value, out var parsed) ? parsed : 0;
            int result = latest is null ? 1 : Tools.CompareVersions(version, latest.Version);

            if (result > 0 || (result == 0 && number > build))
            {
               latest = new Release(version, tag);
               build = number;
            }
         }

         return latest;
      }

      /// <summary>
      /// Finds the manifest of an architecture in the index of an image that's built for several,
      /// or null when what's given isn't an index, which is when it's the manifest itself.
      /// </summary>
      public static string? ParseManifestDigest(string json, string architecture)
      {
         using var document = JsonDocument.Parse(json);

         if (!document.RootElement.TryGetProperty("manifests", out var manifests) || manifests.ValueKind != JsonValueKind.Array) return null;

         foreach (var manifest in manifests.EnumerateArray())
         {
            if (manifest.TryGetProperty("platform", out var platform)
             && platform.TryGetProperty("os", out var os) && os.GetString() == "linux"
             && platform.TryGetProperty("architecture", out var value) && value.GetString() == architecture
             && manifest.TryGetProperty("digest", out var digest))
            {
               return digest.GetString();
            }
         }

         throw new InvalidOperationException($"The image isn't built for {architecture}.");
      }

      /// <summary>Reads the layers out of the manifest of an image.</summary>
      public static List<Layer> ParseLayers(string json)
      {
         using var document = JsonDocument.Parse(json);

         List<Layer> layers = [];

         if (document.RootElement.TryGetProperty("layers", out var items) && items.ValueKind == JsonValueKind.Array)
         {
            foreach (var item in items.EnumerateArray())
            {
               layers.Add(new Layer(item.GetProperty("digest").GetString() ?? "", item.GetProperty("size").GetInt64(), item.GetProperty("mediaType").GetString() ?? ""));
            }
         }

         return layers;
      }

      /// <summary>
      /// Writes the files of the given names that are at the root of an archive, which is where
      /// the image of FFmpeg has its executables, into a directory, and leaves the rest of it.
      /// </summary>
      /// <returns>The names of the ones that were in it.</returns>
      public static async Task<HashSet<string>> ExtractAsync(Stream archive, IReadOnlyCollection<string> names, string directory, CancellationToken cancellationToken = default)
      {
         HashSet<string> found = [];

         await using var reader = new TarReader(archive, leaveOpen: true);

         while (found.Count < names.Count && await reader.GetNextEntryAsync(false, cancellationToken) is { } entry)
         {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;

            // one of the names asked for and nothing else, so that nothing in the archive has a say in where it's written
            string name = entry.Name.StartsWith("./") ? entry.Name[2..] : entry.Name.TrimStart('/');

            if (!names.Contains(name) || !found.Add(name)) continue;

            await using var target = File.Create(Path.Combine(directory, name));
            await entry.DataStream.CopyToAsync(target, cancellationToken);
         }

         return found;
      }

      private async Task<HttpClient> RegistryClient(CancellationToken cancellationToken)
      {
         var client = Client();

         using var document = JsonDocument.Parse(await client.GetStringAsync(string.Format(RegistryToken, FFmpegRepository), cancellationToken));

         client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", document.RootElement.GetProperty("token").GetString());

         return client;
      }

      private async Task<Release?> LatestFFmpeg(CancellationToken cancellationToken)
      {
         using var client = await RegistryClient(cancellationToken);
         using var document = JsonDocument.Parse(await client.GetStringAsync($"{Registry}/{FFmpegRepository}/tags/list", cancellationToken));

         return LatestFFmpegTag(document.RootElement.GetProperty("tags").EnumerateArray().Select(x => x.GetString() ?? ""));
      }

      private static async Task<string> Manifest(HttpClient client, string reference, CancellationToken cancellationToken)
      {
         using var request = new HttpRequestMessage(HttpMethod.Get, $"{Registry}/{FFmpegRepository}/manifests/{reference}");

         foreach (var type in Manifests) request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(type));

         using var response = await client.SendAsync(request, cancellationToken);
         response.EnsureSuccessStatusCode();

         return await response.Content.ReadAsStringAsync(cancellationToken);
      }

      private async Task DownloadFFmpeg(Release release, string directory, IProgress<double> progress, CancellationToken cancellationToken)
      {
         string architecture = FFmpegArchitecture(Host.OS, Host.Architecture) ?? throw new PlatformNotSupportedException();
         string[] names = ["ffmpeg", "ffprobe"];

         using var client = await RegistryClient(cancellationToken);

         string manifest = await Manifest(client, release.Tag, cancellationToken);

         if (ParseManifestDigest(manifest, architecture) is { } digest)
         {
            manifest = await Manifest(client, digest, cancellationToken);
         }

         var layers = ParseLayers(manifest);
         long total = Math.Max(layers.Sum(x => x.Size), 1), done = 0;
         HashSet<string> found = [];

         foreach (var layer in layers)
         {
            if (found.Count == names.Length) break;

            if (!layer.MediaType.EndsWith("gzip", StringComparison.OrdinalIgnoreCase))
            {
               throw new NotSupportedException($"The image has a layer of {layer.MediaType}, which can't be read.");
            }

            using var response = await client.GetAsync($"{Registry}/{FFmpegRepository}/blobs/{layer.Digest}", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            await using (var source = new HashingStream(await response.Content.ReadAsStreamAsync(cancellationToken), hash, x => progress.Report((double)(done + x) / total)))
            {
               await using (var archive = new GZipStream(source, CompressionMode.Decompress, leaveOpen: true))
               {
                  found.UnionWith(await ExtractAsync(archive, [.. names.Except(found)], directory, cancellationToken));
               }

               // the rest of the layer is read as well, as its digest is of all of it
               await source.CopyToAsync(Stream.Null, cancellationToken);
            }

            Verify(hash, layer.Digest.Split(':', 2).Last(), layer.Digest);

            done += layer.Size;
         }

         if (found.Count != names.Length)
         {
            throw new InvalidOperationException($"The image has no {string.Join(" or ", names.Except(found))}.");
         }
      }

      #endregion

      private static void Verify(IncrementalHash hash, string expected, string name)
      {
         string actual = Convert.ToHexStringLower(hash.GetHashAndReset());

         if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
         {
            throw new InvalidDataException($"The checksum of {name} isn't the one published of it.");
         }
      }

      /// <summary>Hashes what's read through it and tells how much of it that is.</summary>
      private sealed class HashingStream(Stream stream, IncrementalHash hash, Action<long> progress) : Stream
      {
         private long _position;

         public override bool CanRead => true;
         public override bool CanSeek => false;
         public override bool CanWrite => false;
         public override long Length => throw new NotSupportedException();
         public override long Position { get => _position; set => throw new NotSupportedException(); }

         public override int Read(byte[] buffer, int offset, int count)
         {
            int read = stream.Read(buffer, offset, count);
            Count(buffer.AsSpan(offset, read));
            return read;
         }

         public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
         {
            int read = await stream.ReadAsync(buffer, cancellationToken);
            Count(buffer.Span[..read]);
            return read;
         }

         public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
         {
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
         }

         private void Count(ReadOnlySpan<byte> data)
         {
            if (data.Length == 0) return;

            hash.AppendData(data);
            progress(_position += data.Length);
         }

         public override void Flush() { }
         public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
         public override void SetLength(long value) => throw new NotSupportedException();
         public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

         protected override void Dispose(bool disposing)
         {
            if (disposing) stream.Dispose();
            base.Dispose(disposing);
         }
      }
   }
}
