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

using System.Security.Claims;
using System.Text;
using Moq;
using Xunit;
using Arcadeia.Hubs;
using Arcadeia.Services;
using Arcadeia.Controllers;
using Arcadeia.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    // An upload that replaces an existing file must not truncate it in place: a reader (image
    // decoder, scanner) that has the old file mapped would fault the process with SIGBUS. The write
    // goes to a temporary file and is moved over the target, so a still-open reader keeps the old
    // content and a failed upload leaves the target untouched.
    public class LibraryControllerUploadOverwriteTests : IDisposable
    {
        private readonly string _base, _homes, _alice;

        public LibraryControllerUploadOverwriteTests()
        {
            _base = Path.Combine(Path.GetTempPath(), "arcadeia-overwrite-" + Guid.NewGuid().ToString("N"));
            _homes = Path.Combine(_base, "Homes");
            _alice = Path.Combine(_homes, "alice");
            Directory.CreateDirectory(_alice);
        }

        public void Dispose()
        {
            try { Directory.Delete(_base, true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        private LibraryController Controller(IDownloadService? downloads = null)
        {
            var s = Activator.CreateInstance<Settings>();
            s.YtDlp = new YtDlpSettings { Options = [] };
            s.Scanner = new ScannerSettings { Folders = [], WatchedFolders = [], IgnoredPatterns = [] };
            s.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = true },
            };
            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(s);

            var folders = new LibraryFolders("alice-id", _alice, _homes, [], [_alice]);
            var lib = new Mock<IMediaLibrary>();
            lib.Setup(m => m.Folders).Returns(folders);
            lib.Setup(m => m.Core).Returns("alice");
            lib.Setup(m => m.Contains(It.IsAny<string?>())).Returns((string? p) => folders.Contains(p));
            lib.Setup(m => m.IsWritable(It.IsAny<string?>(), It.IsAny<bool>()))
               .Returns((string? p, bool priv) => folders.Contains(p) && (priv || folders.IsHome(p)));
            lib.Setup(m => m.GetMediaType(It.IsAny<string>()))
               .Returns((string p) => Path.GetExtension(p).ToLower() == ".mp4" ? MediaContainerType.Video : MediaContainerType.Unknown);
            // The write has already happened by the time this runs; returning null keeps the action going.
            lib.Setup(m => m.InsertMediaFile(It.IsAny<string>(), It.IsAny<IProgress<float>?>()))
               .Returns((MediaFile?)null);

            var services = new Mock<IServiceProvider>();
            services.Setup(m => m.GetService(typeof(IDownloadService))).Returns(downloads);

            var controller = new LibraryController(services.Object, lib.Object, settings.Object,
                Mock.Of<IThumbnailsDatabase>(),
                new NotificationService(Mock.Of<IHubContext<SignalRHub>>(), Options.Create(s)),
                NullLogger<MediaContainer>.Instance);

            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "alice-id"),
                new Claim(ClaimTypes.Name, "alice"),
                new Claim(ClaimTypes.Role, Arcadeia.Users.UserRoles.User),
            ], "Test");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        private static async Task<List<IFormFile>> Parse(string filename, string content)
        {
            const string boundary = "----boundary";
            var body = $"--{boundary}\r\nContent-Disposition: form-data; name=\"files\"; filename=\"{filename}\"\r\n" +
                       $"Content-Type: application/octet-stream\r\n\r\n{content}\r\n--{boundary}--\r\n";
            var bytes = Encoding.UTF8.GetBytes(body);
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "multipart/form-data; boundary=" + boundary;
            ctx.Request.ContentLength = bytes.Length;
            ctx.Request.Body = new MemoryStream(bytes);
            var form = await ctx.Request.ReadFormAsync();
            return [.. form.Files];
        }

        private static string Route(string p) => p.TrimStart(Path.DirectorySeparatorChar);

        [Fact]
        public async Task Overwrite_ReplacesByRename_SoAnOpenReaderKeepsTheOldContentAndNoTempRemains()
        {
            var target = Path.Combine(_alice, "clip.mp4");
            File.WriteAllText(target, "OLD-CONTENT");

            // A reader that still has the original file open (as a native decoder would).
            using var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            await Controller().Post(await Parse("clip.mp4", "NEW-CONTENT"), Route(_alice), UploadConflict.Overwrite);

            // The open reader still sees the original bytes: the file was replaced, not truncated.
            using (var sr = new StreamReader(reader, Encoding.UTF8, leaveOpen: true))
                Assert.Equal("OLD-CONTENT", await sr.ReadToEndAsync());

            Assert.Equal("NEW-CONTENT", File.ReadAllText(target));
            Assert.DoesNotContain(Directory.GetFiles(_alice), f => Path.GetFileName(f).EndsWith(".upload"));
        }

        private static DownloadService Downloads()
        {
            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(Activator.CreateInstance<Settings>());
            return new DownloadService(settings.Object, NullLogger<DownloadService>.Instance);
        }

        // A URL download claims the file it's being made to before the file is there, and an upload
        // of that name would be replaced by the download, or break it, were it written meanwhile.
        [Fact]
        public async Task AnUploadOfANameADownloadHasClaimed_IsRenamedBesideIt()
        {
            var downloads = Downloads();
            using var claim = downloads.ClaimFile(Path.Combine(_alice, "clip.mp4"));

            await Controller(downloads).Post(await Parse("clip.mp4", "UPLOADED"), Route(_alice), UploadConflict.Rename);

            Assert.False(File.Exists(Path.Combine(_alice, "clip.mp4")));
            Assert.Equal("UPLOADED", File.ReadAllText(Path.Combine(_alice, "clip (1).mp4")));
        }

        [Theory]
        [InlineData(UploadConflict.Reject)]
        [InlineData(UploadConflict.Overwrite)]
        public async Task AnUploadOfANameADownloadHasClaimed_IsRefusedOtherwise(UploadConflict conflict)
        {
            var downloads = Downloads();
            using var claim = downloads.ClaimFile(Path.Combine(_alice, "clip.mp4"));

            var result = await Controller(downloads).Post(await Parse("clip.mp4", "UPLOADED"), Route(_alice), conflict);

            Assert.Equal(409, (result as ObjectResult)?.StatusCode);
            Assert.False(File.Exists(Path.Combine(_alice, "clip.mp4")));
            Assert.True(downloads.IsFileClaimed(Path.Combine(_alice, "clip.mp4")), "the claim of the download is left alone");
        }

        [Fact]
        public async Task AnUpload_LetsGoOfItsFileOnceItsDone()
        {
            var downloads = Downloads();

            await Controller(downloads).Post(await Parse("clip.mp4", "UPLOADED"), Route(_alice), UploadConflict.Rename);

            Assert.True(File.Exists(Path.Combine(_alice, "clip.mp4")));
            Assert.False(downloads.IsFileClaimed(Path.Combine(_alice, "clip.mp4")));
        }

        [Fact]
        public async Task AFailedWrite_LeavesTheExistingFileIntactAndNoTempBehind()
        {
            var target = Path.Combine(_alice, "clip.mp4");
            File.WriteAllText(target, "OLD-CONTENT");

            var file = new Mock<IFormFile>();
            file.SetupGet(f => f.FileName).Returns("clip.mp4");
            file.SetupGet(f => f.Length).Returns(42);
            file.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new IOException("disk full"));

            var result = await Controller().Post([file.Object], Route(_alice), UploadConflict.Overwrite);

            Assert.Equal(403, (result as ObjectResult)?.StatusCode);
            Assert.Equal("OLD-CONTENT", File.ReadAllText(target));
            Assert.DoesNotContain(Directory.GetFiles(_alice), f => Path.GetFileName(f).EndsWith(".upload"));
        }

        [Fact]
        public async Task MissingIndexedResult_IsAProcessingFailure()
        {
            var result = await Controller().Post(await Parse("clip.mp4", "CONTENT"), Route(_alice));
            Assert.Equal(422, (result as ObjectResult)?.StatusCode);
        }

        [Theory]
        [InlineData(UploadConflict.Reject)]
        [InlineData(UploadConflict.Rename)]
        public async Task DestinationCreatedDuringCopy_IsNeverOverwritten(UploadConflict conflict)
        {
            var target = Path.Combine(_alice, "clip.mp4");
            var file = new Mock<IFormFile>();
            file.SetupGet(f => f.FileName).Returns("clip.mp4");
            file.SetupGet(f => f.Length).Returns(3);
            file.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
                .Returns(async (Stream stream, CancellationToken token) =>
                {
                    File.WriteAllText(target, "OTHER-WRITER");
                    await stream.WriteAsync(Encoding.UTF8.GetBytes("NEW"), token);
                });
            var result = await Controller().Post([file.Object], Route(_alice), conflict);
            Assert.Equal(409, (result as ObjectResult)?.StatusCode);
            Assert.Equal("OTHER-WRITER", File.ReadAllText(target));
            Assert.Single(Directory.GetFiles(_alice));
        }

        private Mock<IDownloadService> DownloadMock(DownloadService state, string? name = "clip.mp4")
        {
            var mock = new Mock<IDownloadService>();
            mock.Setup(d => d.Track(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string owner, string url, string path) => state.Track(owner, url, path));
            mock.Setup(d => d.ClaimFile(It.IsAny<string>())).Returns((string path) => state.ClaimFile(path));
            mock.Setup(d => d.IsFileClaimed(It.IsAny<string>())).Returns((string path) => state.IsFileClaimed(path));
            mock.Setup(d => d.GetMediaInfoAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new DownloadService.MediaInfo(null, name));
            return mock;
        }

        [Fact]
        public async Task UrlCancelledAfterDownload_LeavesOldDestinationIntact()
        {
            const string url = "https://8.8.8.8/clip"; // literal: the guard does no DNS lookup
            var target = Path.Combine(_alice, "clip.mp4");
            File.WriteAllText(target, "OLD");
            var state = Downloads();
            var download = DownloadMock(state);
            download.Setup(d => d.DownloadMediaFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IProgress<string>?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string u, string stage, IProgress<string>? progress, string name, CancellationToken token) =>
                {
                    Assert.NotEqual(_alice, stage);
                    var file = Path.Combine(stage, name);
                    File.WriteAllText(file, "NEW");
                    Assert.Equal(DownloadService.Cancellation.Cancelled, state.Cancel("alice", url, _alice));
                    return Task.FromResult<string?>(file);
                });
            await Controller(download.Object).Upload(url, _alice, UploadConflict.Overwrite, reupload: true);
            Assert.Equal("OLD", File.ReadAllText(target));
            Assert.Empty(Directory.GetDirectories(_alice));
            Assert.False(state.IsFileClaimed(target));
            Assert.False(state.Running("alice", url, _alice));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("../outside.mp4")]
        [InlineData("bad\nname.mp4")]
        public async Task UrlWithoutOneSafeFilename_DoesNotStartDownloading(string? name)
        {
            var download = DownloadMock(Downloads(), name);
            await Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, reupload: true);
            download.Verify(d => d.DownloadMediaFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IProgress<string>?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Empty(Directory.GetFileSystemEntries(_alice));
        }

        [Fact]
        public async Task UrlOverwrite_CommitsStagedContentAndCleansStaging()
        {
            var target = Path.Combine(_alice, "clip.mp4");
            File.WriteAllText(target, "OLD");
            using var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var download = DownloadMock(Downloads());
            download.Setup(d => d.DownloadMediaFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IProgress<string>?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string u, string stage, IProgress<string>? progress, string name, CancellationToken token) =>
                {
                    Assert.Equal("OLD", File.ReadAllText(target));
                    var file = Path.Combine(stage, name);
                    File.WriteAllText(file, "NEW");
                    return Task.FromResult<string?>(file);
                });
            await Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, UploadConflict.Overwrite, reupload: true);
            Assert.Equal("NEW", File.ReadAllText(target));
            using var oldReader = new StreamReader(reader);
            Assert.Equal("OLD", await oldReader.ReadToEndAsync());
            Assert.Empty(Directory.GetDirectories(_alice));
        }

        /// <summary>Has the download leave files in its staging folder, the first of them the one it reports.</summary>
        private static void Downloads(Mock<IDownloadService> download, params string[] files)
        {
            download.Setup(d => d.DownloadMediaFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IProgress<string>?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string u, string stage, IProgress<string>? progress, string name, CancellationToken token) =>
                {
                    foreach (var file in files) File.WriteAllText(Path.Combine(stage, file), "NEW " + file);
                    return Task.FromResult<string?>(Path.Combine(stage, files[0]));
                });
        }

        // An option of the admin's such as --remux-video has yt-dlp end with another extension than
        // the one it told ahead of the download, which is the file to keep all the same.
        [Fact]
        public async Task UrlWhoseFileEndsWithAnotherExtension_IsKeptUnderItsRealName()
        {
            var state = Downloads();
            var download = DownloadMock(state);
            Downloads(download, "clip.mkv");

            await Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, reupload: true);

            Assert.Equal("NEW clip.mkv", File.ReadAllText(Path.Combine(_alice, "clip.mkv")));
            Assert.False(File.Exists(Path.Combine(_alice, "clip.mp4")));
            Assert.Empty(Directory.GetDirectories(_alice));
            Assert.False(state.IsFileClaimed(Path.Combine(_alice, "clip.mkv")));
        }

        [Fact]
        public async Task UrlWhoseRealNameIsTaken_FollowsTheConflictPolicy()
        {
            File.WriteAllText(Path.Combine(_alice, "clip.mkv"), "OLD");
            var download = DownloadMock(Downloads());
            Downloads(download, "clip.mkv");

            await Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, UploadConflict.Rename, reupload: true);

            Assert.Equal("OLD", File.ReadAllText(Path.Combine(_alice, "clip.mkv")));
            Assert.Equal("NEW clip.mkv", File.ReadAllText(Path.Combine(_alice, "clip (1).mkv")));

            var rejected = DownloadMock(Downloads());
            Downloads(rejected, "clip.mkv");

            await Controller(rejected.Object).Upload("https://8.8.8.8/clip", _alice, UploadConflict.Reject, reupload: true);

            Assert.Equal("OLD", File.ReadAllText(Path.Combine(_alice, "clip.mkv")));
            Assert.Empty(Directory.GetDirectories(_alice));
        }

        // The subtitles, the thumbnail and the like that yt-dlp is set to write beside the file are
        // kept beside it, as they were when it downloaded into the folder itself.
        [Fact]
        public async Task UrlWithFilesBesideIt_KeepsThemBesideIt()
        {
            File.WriteAllText(Path.Combine(_alice, "clip.jpg"), "OLD");
            var download = DownloadMock(Downloads());
            Downloads(download, "clip.mp4", "clip.en.vtt", "clip.jpg");

            await Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, reupload: true);

            Assert.Equal("NEW clip.mp4", File.ReadAllText(Path.Combine(_alice, "clip.mp4")));
            Assert.Equal("NEW clip.en.vtt", File.ReadAllText(Path.Combine(_alice, "clip.en.vtt")));
            // one that's there already isn't replaced
            Assert.Equal("OLD", File.ReadAllText(Path.Combine(_alice, "clip.jpg")));
            Assert.Empty(Directory.GetDirectories(_alice));
        }

        [Fact]
        public async Task UrlWithFilesBesideIt_RenamesThemWithIt()
        {
            File.WriteAllText(Path.Combine(_alice, "clip.mkv"), "OLD");
            var download = DownloadMock(Downloads());
            Downloads(download, "clip.mkv", "clip.en.vtt");

            await Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, UploadConflict.Rename, reupload: true);

            Assert.Equal("NEW clip.mkv", File.ReadAllText(Path.Combine(_alice, "clip (1).mkv")));
            Assert.Equal("NEW clip.en.vtt", File.ReadAllText(Path.Combine(_alice, "clip (1).en.vtt")));
        }

        // A look-up that failed or gave up tells nothing of the URL, which is downloaded all the same
        // and named by what arrives.
        [Fact]
        public async Task UrlWhoseLookUpFailed_IsDownloadedAllTheSame()
        {
            var download = DownloadMock(Downloads());
            download.Setup(d => d.GetMediaInfoAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((DownloadService.MediaInfo?)null);
            Downloads(download, "Some Title.mp4");

            await Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, reupload: true);

            Assert.Equal("NEW Some Title.mp4", File.ReadAllText(Path.Combine(_alice, "Some Title.mp4")));
            Assert.Empty(Directory.GetDirectories(_alice));
        }

        [Fact]
        public async Task UrlThatLeavesSeveralMediaFiles_IsRefused()
        {
            var download = DownloadMock(Downloads());
            download.Setup(d => d.GetMediaInfoAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((DownloadService.MediaInfo?)null);
            Downloads(download, "second.mp4", "first.mp4");

            await Assert.ThrowsAsync<IOException>(() => Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, reupload: true));

            Assert.Empty(Directory.GetFileSystemEntries(_alice));
        }

        // How a download ended is kept for a page that lost its progress: what yt-dlp said went wrong
        // on the way says more than the failure it's told to have ended with.
        [Theory]
        [InlineData("Error: Unable to download video: HTTP Error 403\n", "Unable to download video: HTTP Error 403")]
        [InlineData("Downloading: 0.500\n", "Media file downloading failed.")]
        public async Task UrlThatFailsToDownload_IsKeptAsFailedByWhatWentWrong(string progressed, string reason)
        {
            const string url = "https://8.8.8.8/clip";
            var state = Downloads();
            var download = DownloadMock(state);
            download.Setup(d => d.Remember(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DownloadService.Outcome>()))
                .Callback((string owner, string u, string path, DownloadService.Outcome outcome) => state.Remember(owner, u, path, outcome));
            download.Setup(d => d.DownloadMediaFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IProgress<string>?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string u, string stage, IProgress<string>? progress, string name, CancellationToken token) =>
                {
                    progress?.Report(progressed);
                    return Task.FromResult<string?>(null);
                });

            await Controller(download.Object).Upload(url, _alice, reupload: true);

            var outcome = state.Recall("alice", url, _alice);
            Assert.Equal(DownloadService.Outcome.Failed, outcome?.State);
            Assert.Equal(reason, outcome?.Reason);
        }

        [Theory]
        [InlineData(UploadConflict.Reject)]
        [InlineData(UploadConflict.Rename)]
        public async Task UrlDestinationCreatedDuringDownload_IsNotReplaced(UploadConflict conflict)
        {
            var target = Path.Combine(_alice, "clip.mp4");
            var state = Downloads();
            var download = DownloadMock(state);
            download.Setup(d => d.DownloadMediaFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IProgress<string>?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string u, string stage, IProgress<string>? progress, string name, CancellationToken token) =>
                {
                    var file = Path.Combine(stage, name);
                    File.WriteAllText(file, "NEW");
                    File.WriteAllText(target, "OTHER-WRITER");
                    return Task.FromResult<string?>(file);
                });
            await Assert.ThrowsAsync<IOException>(() => Controller(download.Object).Upload("https://8.8.8.8/clip", _alice, conflict, reupload: true));
            Assert.Equal("OTHER-WRITER", File.ReadAllText(target));
            Assert.Empty(Directory.GetDirectories(_alice));
            Assert.False(state.IsFileClaimed(target));
        }
    }
}
