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

using Moq;
using Xunit;
using System.Net;
using System.Text;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arcadeia.Services;
using Arcadeia.Controllers;
using Arcadeia.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    public class ComponentServiceTests : IDisposable
    {
        // the tags the image of FFmpeg has had, among them ones of an architecture, of a build and of a trial
        private static readonly string[] Tags =
        [
            "8.1", "8.1-amd64", "8.1.1", "8.1.1-arm64", "8.1.2", "9.0", "9.0.2", "9.0.2-1", "9.0.2-1-amd64",
            "9.1", "9.1-1", "9.1-1-amd64", "9.1-1-arm64", "9.1-amd64", "9.1-gzip-test", "9.1-gzip-test-arm64", "latest", "10-dev",
        ];

        private readonly string _root = Path.Combine(Path.GetTempPath(), "arcadeia-tests-" + Guid.NewGuid().ToString("N"));

        private readonly Settings _settings;

        /// <summary>What's answered to each address that's asked for, which is not found for the rest.</summary>
        private readonly Dictionary<string, Func<HttpResponseMessage>> _responses = [];

        private readonly List<HttpRequestMessage> _requests = [];

        public ComponentServiceTests()
        {
            Directory.CreateDirectory(_root);

            _settings = (Settings)RuntimeHelpers.GetUninitializedObject(typeof(Settings));
            _settings.Thumbnails = new ThumbnailsSettings { Database = new ThumbnailsDatabaseSettings { Name = "Thumbnails.db", Path = _root }, Video = [], Photo = [], Audio = [] };
            _settings.FFmpeg = new FFmpegSettings();
            _settings.YtDlp = new YtDlpSettings { Options = [] };
            _settings.Transcription = new TranscriptionSettings { Model = "" };
            _settings.Security = new SecuritySettings { Library = new SecurityLibrarySettings { ReadOnly = false }, Settings = new SecuritySettingsSettings { ReadOnly = false } };
        }

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private sealed class Handler(ComponentServiceTests tests) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                lock (tests._requests) tests._requests.Add(request);

                return Task.FromResult(tests._responses.TryGetValue(request.RequestUri!.ToString(), out var response) ? response() : new HttpResponseMessage(HttpStatusCode.NotFound));
            }
        }

        private ComponentService Service(OSPlatform? os = null, Architecture architecture = Architecture.Arm64)
        {
            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(_settings);

            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(m => m.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new Handler(this)));

            var lifetime = new Mock<IHostApplicationLifetime>();
            lifetime.Setup(m => m.ApplicationStopping).Returns(CancellationToken.None);

            var service = new ComponentService(settings.Object, factory.Object, NullLogger<ComponentService>.Instance, lifetime.Object);

            return os is null ? service : new ComponentService(settings.Object, factory.Object, NullLogger<ComponentService>.Instance, lifetime.Object) { Host = (os.Value, architecture) };
        }

        private static HttpResponseMessage Text(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content) };

        private static HttpResponseMessage Bytes(byte[] content) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

        private static byte[] Script(string output) => Encoding.ASCII.GetBytes($"#!/bin/sh\necho \"{output}\"\n");

        private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

        /// <summary>An archive as a layer of an image is, of the given files by their paths.</summary>
        private static byte[] Archive(params (string Path, byte[] Content)[] files)
        {
            using var stream = new MemoryStream();

            using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
            using (var writer = new TarWriter(gzip))
            {
                foreach (var (path, content) in files)
                {
                    writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, path) { DataStream = new MemoryStream(content) });
                }
            }

            return stream.ToArray();
        }

        private static async Task<ComponentService.Status> Updated(ComponentService service, string name)
        {
            for (int i = 0; i < 300; i++)
            {
                var status = (await service.Updates())[name];
                if (!status.Updating) return status;
                await Task.Delay(100);
            }

            throw new TimeoutException($"{name} is still being updated.");
        }

        /// <summary>Has yt-dlp released as a script that tells a version, for the platform the tests run on.</summary>
        private byte[] ReleaseYtDlp(ComponentService service, string version, string? checksum = null)
        {
            var (os, architecture) = service.Host;
            string asset = ComponentService.YtDlpAsset(os, architecture)!;
            byte[] script = Script(version);

            _responses["https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest"] = () => Text($"{{\"tag_name\":\"{version}\",\"assets\":[]}}");
            _responses[$"https://github.com/yt-dlp/yt-dlp/releases/download/{version}/SHA2-256SUMS"] = () => Text($"{Sha256(Script("other"))}  yt-dlp.tar.gz\n{checksum ?? Sha256(script)}  {asset}\n");
            _responses[$"https://github.com/yt-dlp/yt-dlp/releases/download/{version}/{asset}"] = () => Bytes(script);

            return script;
        }

        /// <summary>Has FFmpeg released as an image of scripts that tell a version, for Linux on arm64.</summary>
        private void ReleaseFFmpeg(string version, string tag, Func<string, string>? digest = null)
        {
            const string registry = "https://registry-1.docker.io/v2/mwader/static-ffmpeg";

            byte[] layer = Archive(
                ("doc/readme.txt", Encoding.ASCII.GetBytes("readme")),
                ("ffmpeg", Script($"ffmpeg version {version} Copyright (c) the FFmpeg developers")),
                ("ffprobe", Script($"ffprobe version {version} Copyright (c) the FFmpeg developers")),
                ("ffplay", Script("left where it is")));
            string layerDigest = "sha256:" + Sha256(layer);
            string manifest = $"{{\"layers\":[{{\"mediaType\":\"application/vnd.oci.image.layer.v1.tar+gzip\",\"size\":{layer.Length},\"digest\":\"{(digest ?? (x => x))(layerDigest)}\"}}]}}";
            string index = "{\"manifests\":[{\"digest\":\"sha256:amd\",\"platform\":{\"architecture\":\"amd64\",\"os\":\"linux\"}},{\"digest\":\"sha256:arm\",\"platform\":{\"architecture\":\"arm64\",\"os\":\"linux\"}}]}";

            _responses["https://auth.docker.io/token?service=registry.docker.io&scope=repository:mwader/static-ffmpeg:pull"] = () => Text("{\"token\":\"secret\"}");
            _responses[$"{registry}/tags/list"] = () => Text("{\"tags\":[" + string.Join(",", Tags.Append(tag).Select(x => $"\"{x}\"")) + "]}");
            _responses[$"{registry}/manifests/{tag}"] = () => Text(index);
            _responses[$"{registry}/manifests/sha256:arm"] = () => Text(manifest);
            _responses[$"{registry}/blobs/{layerDigest}"] = () => Bytes(layer);
        }

        [Fact]
        public void LatestFFmpegTag_IsTheLastBuildOfTheHighestVersion()
        {
            Assert.Equal(new ComponentService.Release("9.1", "9.1-1"), ComponentService.LatestFFmpegTag(Tags));
            Assert.Equal(new ComponentService.Release("10.0.1", "10.0.1"), ComponentService.LatestFFmpegTag(Tags.Append("10.0.1").Reverse()));
            Assert.Null(ComponentService.LatestFFmpegTag(["latest", "latest-arm64"]));
        }

        [Theory]
        [InlineData("{\"tag_name\":\"2026.12.06\",\"assets\":[]}", "2026.12.06")]
        [InlineData("{\"tag_name\":\"v1.9.6\"}", "v1.9.6")]
        [InlineData("{\"message\":\"API rate limit exceeded\"}", null)]
        [InlineData("<html>", null)]
        public void ParseReleaseTag_ReadsTheTag(string json, string? expected)
        {
            Assert.Equal(expected, ComponentService.ParseReleaseTag(json));
        }

        [Theory]
        [InlineData("yt-dlp", "72dc239e")]
        [InlineData("yt-dlp_linux", "babeaad7")]
        [InlineData("yt-dlp_linux_aarch64", "08f4e51c")]
        [InlineData("yt-dlp_macos", null)]
        public void ParseChecksum_FindsTheOneOfTheFile(string file, string? expected)
        {
            const string checksums = "72DC239E  yt-dlp\nbabeaad7  yt-dlp_linux\na8ecb0d9  yt-dlp_linux.zip\n08f4e51c *yt-dlp_linux_aarch64\n\n";

            Assert.Equal(expected, ComponentService.ParseChecksum(checksums, file));
        }

        [Fact]
        public void ParseManifestDigest_FindsTheManifestOfTheArchitecture()
        {
            const string index = "{\"mediaType\":\"application/vnd.oci.image.index.v1+json\",\"manifests\":[{\"digest\":\"sha256:a\",\"platform\":{\"architecture\":\"amd64\",\"os\":\"linux\"}},{\"digest\":\"sha256:b\",\"platform\":{\"architecture\":\"arm64\",\"os\":\"linux\"}},{\"digest\":\"sha256:c\",\"platform\":{\"architecture\":\"unknown\",\"os\":\"unknown\"}}]}";

            Assert.Equal("sha256:b", ComponentService.ParseManifestDigest(index, "arm64"));
            Assert.Throws<InvalidOperationException>(() => ComponentService.ParseManifestDigest(index, "riscv64"));
            Assert.Null(ComponentService.ParseManifestDigest("{\"layers\":[]}", "arm64"));
        }

        [Fact]
        public void ParseLayers_ReadsTheLayers()
        {
            const string manifest = "{\"config\":{},\"layers\":[{\"mediaType\":\"application/vnd.oci.image.layer.v1.tar+gzip\",\"size\":129290040,\"digest\":\"sha256:3a8b\"}]}";

            Assert.Equal([new ComponentService.Layer("sha256:3a8b", 129290040, "application/vnd.oci.image.layer.v1.tar+gzip")], ComponentService.ParseLayers(manifest));
            Assert.Empty(ComponentService.ParseLayers("{}"));
        }

        [Theory]
        [InlineData(null, "8.1.1", true)]      // it doesn't run
        [InlineData(null, null, true)]
        [InlineData("9.1", "8.1.1", false)]    // it's newer than the one of the image
        [InlineData("9.1", null, false)]       // it's the only one there is
        [InlineData("9.1", "9.1", true)]       // the image has caught up
        [InlineData("9.1", "9.1.1", true)]
        [InlineData("2026.12.06", "2026.12.6", true)]
        public void Stale_IsOfAnUpdateTheImageHasCaughtUpWith(string? updated, string? bundled, bool expected)
        {
            Assert.Equal(expected, ComponentService.Stale(updated, bundled));
        }

        [Theory]
        [InlineData("Linux", Architecture.X64, "yt-dlp_linux", "amd64")]
        [InlineData("Linux", Architecture.Arm64, "yt-dlp_linux_aarch64", "arm64")]
        [InlineData("Linux", Architecture.Arm, null, null)]
        [InlineData("OSX", Architecture.Arm64, "yt-dlp_macos", null)]
        [InlineData("Windows", Architecture.X64, "yt-dlp.exe", null)]
        public void Platforms_HaveTheFilesReleasedForThem(string os, Architecture architecture, string? ytDlp, string? ffmpeg)
        {
            Assert.Equal(ytDlp, ComponentService.YtDlpAsset(OSPlatform.Create(os.ToUpperInvariant()), architecture));
            Assert.Equal(ffmpeg, ComponentService.FFmpegArchitecture(OSPlatform.Create(os.ToUpperInvariant()), architecture));
        }

        [Fact]
        public async Task ExtractAsync_WritesTheNamedFilesAtTheRootAlone()
        {
            byte[] archive = Archive(
                ("doc/ffmpeg", [1]),
                ("../../ffprobe", [1, 1]),
                ("usr/local/bin/ffmpeg", [1, 1, 1]),
                ("./ffmpeg", [2]),
                ("ffplay", [3]),
                ("ffprobe", [4, 4]),
                ("ffmpeg", [5]));

            using var stream = new GZipStream(new MemoryStream(archive), CompressionMode.Decompress);

            var found = await ComponentService.ExtractAsync(stream, ["ffmpeg", "ffprobe"], _root);

            Assert.Equal(["ffmpeg", "ffprobe"], found.Order());
            Assert.Equal([2], File.ReadAllBytes(Path.Combine(_root, "ffmpeg")));
            Assert.Equal([4, 4], File.ReadAllBytes(Path.Combine(_root, "ffprobe")));
            Assert.Equal(2, Directory.GetFileSystemEntries(_root).Length);
            Assert.False(File.Exists(Path.Combine(_root, "..", "..", "ffprobe")));

            // an archive that only has them elsewhere has none of them
            using var other = new GZipStream(new MemoryStream(Archive(("usr/bin/ffmpeg", [1]))), CompressionMode.Decompress);

            Assert.Empty(await ComponentService.ExtractAsync(other, ["ffmpeg", "ffprobe"], Path.Combine(_root, "missing")));
        }

        [Fact]
        public async Task Cleanup_RemovesWhatDoesNotRunAndKeepsWhatDoes()
        {
            if (OperatingSystem.IsWindows()) return;

            // a tool no PATH has, so that there's none of the image to compare with
            string[] broken = ["arcadeia-broken", "arcadeia-broken-probe"], working = ["arcadeia-working"], partial = ["arcadeia-partial", "arcadeia-partial-probe"];

            foreach (var name in broken) File.WriteAllText(Path.Combine(_root, name), "not an executable");
            File.WriteAllBytes(Path.Combine(_root, working[0]), Script("1.2.3"));
            File.SetUnixFileMode(Path.Combine(_root, working[0]), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.WriteAllBytes(Path.Combine(_root, partial[1]), Script("1.2.3"));

            Assert.True(await ComponentService.Cleanup(_root, broken, "--version"));
            Assert.False(await ComponentService.Cleanup(_root, working, "--version"));
            Assert.True(await ComponentService.Cleanup(_root, partial, "--version"));
            Assert.False(await ComponentService.Cleanup(_root, ["arcadeia-missing"], "--version"));

            Assert.Equal([Path.Combine(_root, working[0])], Directory.GetFiles(_root));
        }

        [Fact]
        public async Task Update_InstallsTheLatestYtDlpOfTheChecksumPublished()
        {
            if (OperatingSystem.IsWindows()) return;

            var service = Service();
            byte[] script = ReleaseYtDlp(service, "2099.01.02");

            Assert.Equal(ComponentService.Start.Started, service.Update("YT-DLP"));

            var status = await Updated(service, "yt-dlp");
            string installed = Path.Combine(service.Directory, "yt-dlp");

            Assert.Null(status.Error);
            Assert.Null(status.Progress);
            Assert.False(status.Available);
            Assert.Equal("2099.01.02", status.Latest);
            Assert.Equal(script, File.ReadAllBytes(installed));
            Assert.Equal("2099.01.02", (await service.Versions())["yt-dlp"]);
            Assert.Equal(installed, Tools.Executable(null, service.Directory, "yt-dlp"));
            Assert.False(Directory.Exists(Path.Combine(service.Directory, "download")));
        }

        [Fact]
        public async Task Update_LeavesWhatIsNotOfTheChecksumPublished()
        {
            if (OperatingSystem.IsWindows()) return;

            var service = Service();
            ReleaseYtDlp(service, "2099.01.02", Sha256(Script("something else")));

            Assert.Equal(ComponentService.Start.Started, service.Update("yt-dlp"));

            var status = await Updated(service, "yt-dlp");

            Assert.Contains("checksum", status.Error);
            Assert.False(File.Exists(Path.Combine(service.Directory, "yt-dlp")));
            Assert.False(Directory.Exists(Path.Combine(service.Directory, "download")));
        }

        [Fact]
        public async Task Update_LeavesWhatDoesNotRun()
        {
            if (OperatingSystem.IsWindows()) return;

            var service = Service();
            var (os, architecture) = service.Host;
            byte[] garbage = [1, 2, 3, 4];

            ReleaseYtDlp(service, "2099.01.02", Sha256(garbage));
            _responses[$"https://github.com/yt-dlp/yt-dlp/releases/download/2099.01.02/{ComponentService.YtDlpAsset(os, architecture)}"] = () => Bytes(garbage);

            Assert.Equal(ComponentService.Start.Started, service.Update("yt-dlp"));

            var status = await Updated(service, "yt-dlp");

            Assert.Contains("doesn't run", status.Error);
            Assert.False(File.Exists(Path.Combine(service.Directory, "yt-dlp")));
        }

        [Fact]
        public async Task Update_InstallsTheLatestFFmpegOutOfItsImage()
        {
            if (OperatingSystem.IsWindows()) return;

            var service = Service(OSPlatform.Linux);
            ReleaseFFmpeg("99.1", "99.1-2");

            Assert.Equal(ComponentService.Start.Started, service.Update("FFmpeg"));

            var status = await Updated(service, "FFmpeg");

            Assert.Null(status.Error);
            Assert.False(status.Available);
            Assert.Equal("99.1", status.Latest);
            Assert.Equal(["ffmpeg", "ffprobe"], Directory.GetFiles(service.Directory).Select(Path.GetFileName).Order());
            Assert.Equal("99.1", (await service.Versions())["FFmpeg"]);
            Assert.Equal("99.1", await Tools.Version(Path.Combine(service.Directory, "ffprobe"), "-version"));

            // the token is for the registry alone
            lock (_requests)
            {
                Assert.All(_requests.Where(x => x.RequestUri!.Host == "registry-1.docker.io"), x => Assert.Equal("secret", x.Headers.Authorization?.Parameter));
                Assert.DoesNotContain(_requests, x => x.RequestUri!.Host != "registry-1.docker.io" && x.RequestUri.Host != "auth.docker.io" && x.Headers.Authorization is not null);
            }
        }

        [Fact]
        public async Task Update_LeavesTheFFmpegOfALayerThatIsNotOfItsDigest()
        {
            if (OperatingSystem.IsWindows()) return;

            var service = Service(OSPlatform.Linux);
            string actual = "";

            ReleaseFFmpeg("99.1", "99.1", x => { actual = x; return "sha256:" + Sha256([0]); });
            _responses[$"https://registry-1.docker.io/v2/mwader/static-ffmpeg/blobs/sha256:{Sha256([0])}"] = _responses[$"https://registry-1.docker.io/v2/mwader/static-ffmpeg/blobs/{actual}"];

            Assert.Equal(ComponentService.Start.Started, service.Update("FFmpeg"));

            var status = await Updated(service, "FFmpeg");

            Assert.Contains("checksum", status.Error);
            Assert.Empty(Directory.GetFiles(service.Directory));
        }

        [Fact]
        public async Task Update_IsOfOneComponentAtATime()
        {
            if (OperatingSystem.IsWindows()) return;

            var service = Service(OSPlatform.Linux);
            var gate = new TaskCompletionSource();

            ReleaseFFmpeg("99.1", "99.1");
            ReleaseYtDlp(service, "2099.01.02");

            // the release of yt-dlp is asked for and isn't answered until FFmpeg has been turned away, and then
            // with an answer of its own to whoever asks, as it's asked for again by the one that follows the update
            var answer = _responses["https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest"];
            _responses["https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest"] = () => { gate.Task.GetAwaiter().GetResult(); return answer(); };

            Assert.Equal(ComponentService.Start.Started, service.Update("yt-dlp"));
            Assert.Equal(ComponentService.Start.Busy, service.Update("FFmpeg"));
            Assert.Equal(ComponentService.Start.Busy, service.Update("yt-dlp"));

            gate.SetResult();

            Assert.Null((await Updated(service, "yt-dlp")).Error);
            Assert.Equal(ComponentService.Start.Started, service.Update("FFmpeg"));
            Assert.Null((await Updated(service, "FFmpeg")).Error);
        }

        [Fact]
        public async Task Update_IsOnlyOfWhatCanBeUpdatedInHere()
        {
            var service = Service(OSPlatform.Linux);

            Assert.Equal(ComponentService.Start.NotFound, service.Update("Apache Solr"));
            Assert.Equal(ComponentService.Start.NotFound, service.Update("../ffmpeg"));

            // whisper.cpp is built of its source, and FFmpeg is of an image built for Linux alone
            Assert.Equal(ComponentService.Start.NotUpdatable, service.Update("whisper.cpp"));
            Assert.Equal(ComponentService.Start.NotUpdatable, Service(OSPlatform.OSX).Update("FFmpeg"));
            Assert.Equal(ComponentService.Start.NotUpdatable, Service(OSPlatform.Linux, Architecture.Arm).Update("yt-dlp"));

            // one of a configured path is left to whoever has configured it
            _settings.YtDlp.Path = _root;
            Assert.Equal(ComponentService.Start.NotUpdatable, service.Update("yt-dlp"));
            _settings.YtDlp.Path = null;

            _settings.Security.Settings.ReadOnly = true;
            Assert.Equal(ComponentService.Start.NotUpdatable, service.Update("yt-dlp"));
            Assert.All(await service.Updates(), x => Assert.False(x.Value.Updatable));

            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public async Task Updates_TellOfTheLatestVersionsAndOfTheOnesThatCannotBeAsked()
        {
            var service = Service(OSPlatform.Linux);

            ReleaseFFmpeg("99.1", "99.1-2");
            _responses["https://api.github.com/repos/ggml-org/whisper.cpp/releases/latest"] = () => Text("{\"tag_name\":\"v99.9.6\"}");

            var updates = await service.Updates();

            Assert.Equal(["FFmpeg", "whisper.cpp", "yt-dlp"], updates.Keys.Order());
            Assert.Equal("99.1", updates["FFmpeg"].Latest);
            Assert.True(updates["FFmpeg"].Updatable);
            Assert.Equal("99.9.6", updates["whisper.cpp"].Latest);
            Assert.False(updates["whisper.cpp"].Updatable);
            Assert.Null(updates["yt-dlp"].Latest);
            Assert.False(updates["yt-dlp"].Available);
            Assert.All(updates.Values, x => Assert.False(x.Updating));

            // asked for again, it's what was learned the first time, without asking whoever told it
            int requests = _requests.Count;
            ReleaseFFmpeg("99.2", "99.2");

            Assert.Equal("99.1", (await service.Updates())["FFmpeg"].Latest);
            Assert.Equal(requests, _requests.Count);
        }

        [Fact]
        public void Controller_TurnsAnUpdateAwayWhenTheSettingsAreReadOnly()
        {
            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(_settings);

            var components = new Mock<IComponentService>();
            components.Setup(m => m.Update("yt-dlp")).Returns(ComponentService.Start.Started);
            components.Setup(m => m.Update("FFmpeg")).Returns(ComponentService.Start.Busy);
            components.Setup(m => m.Update("whisper.cpp")).Returns(ComponentService.Start.NotUpdatable);
            components.Setup(m => m.Update("nothing")).Returns(ComponentService.Start.NotFound);

            var controller = new AboutController(NullLogger<AboutController>.Instance, settings.Object, components.Object);

            Assert.IsType<AcceptedResult>(controller.Update("yt-dlp"));
            Assert.IsType<ConflictObjectResult>(controller.Update("FFmpeg"));
            Assert.IsType<BadRequestObjectResult>(controller.Update("whisper.cpp"));
            Assert.IsType<NotFoundObjectResult>(controller.Update("nothing"));

            _settings.Security.Settings.ReadOnly = true;
            components.Invocations.Clear();

            Assert.Equal(401, Assert.IsType<ObjectResult>(controller.Update("yt-dlp")).StatusCode);
            components.Verify(m => m.Update(It.IsAny<string>()), Times.Never);
        }
    }
}
