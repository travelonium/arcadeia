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
using Xunit;
using Moq;
using Arcadeia.Configuration;
using Arcadeia.Controllers;
using Arcadeia.Services;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    // Two downloads at once must not share what they write: the same video from two addresses gets
    // the same name, and the fragments of one were renamed away by the other. A reloaded page must also
    // be able to tell a download is still running while it's being looked up, not only once it's begun.
    public class DownloadServiceClaimsTests : IDisposable
    {
        // Under the test's own base directory, so the stand-in script sits on an executable mount
        private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "arcadeia-ytdlp-claims-" + Guid.NewGuid().ToString("N"));

        public DownloadServiceClaimsTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        private void WriteStandIn(string body)
        {
            var script = Path.Combine(_dir, "yt-dlp");
            File.WriteAllText(script, "#!/bin/sh\n" + body);
#pragma warning disable CA1416 // SetUnixFileMode is unsupported on Windows, which these tests never run on.
            File.SetUnixFileMode(script,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
#pragma warning restore CA1416
        }

        private DownloadService NewService()
        {
            var s = Activator.CreateInstance<Settings>();
            s.YtDlp = new YtDlpSettings
            {
                Path = _dir,
                Options = [],
                LookupTimeoutSeconds = 60,
                DownloadTimeoutSeconds = 60,
            };

            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(s);

            return new DownloadService(settings.Object, NullLogger<DownloadService>.Instance);
        }

        [Fact]
        public async Task EachDownload_IsPutTogetherInATemporaryFolderOfItsOwn_WhichIsRemovedAfter()
        {
            // The stand-in records the temporary folder it's given and leaves a fragment in it, as a
            // download that failed half-way does.
            var log = Path.Combine(_dir, "temps");
            WriteStandIn(
                "while [ $# -gt 0 ]; do\n" +
                "  case \"$1\" in temp:*) t=\"${1#temp:}\"; echo \"$t\" >> '" + log + "'; mkdir -p \"$t\"; touch \"$t/video.mp4.part-Frag1\";; esac\n" +
                "  shift\n" +
                "done\n" +
                "exit 1\n");
            var service = NewService();

            await Task.WhenAll(
                service.DownloadMediaFileAsync("https://example.test/a", _dir, null, "video.mp4"),
                service.DownloadMediaFileAsync("https://example.test/b", _dir, null, "video.mp4"));

            var temps = File.ReadAllLines(log);

            Assert.Equal(2, temps.Length);
            Assert.NotEqual(temps[0], temps[1]);
            Assert.All(temps, temp => Assert.False(Directory.Exists(temp), $"{temp} was removed"));
        }

        [Fact]
        public void ATrackedUrl_IsDownloadingUntilEveryTrackingOfItEnds()
        {
            var service = NewService();

            var first = service.Track("alice", "https://example.test/a", "/library/");
            var second = service.Track("alice", "https://example.test/a", "/library/");

            Assert.True(service.Running("alice", "https://example.test/a", "/library/"));

            first.Dispose();
            first.Dispose(); // only counted once

            Assert.True(service.Running("alice", "https://example.test/a", "/library/"), "the other tracking still holds it");

            second.Dispose();

            Assert.False(service.Running("alice", "https://example.test/a", "/library/"));
        }

        [Fact]
        public async Task ACancelledLookUp_StopsAtOnceAndSaysSo()
        {
            WriteStandIn("sleep 30\n");
            var service = NewService();

            using var tracking = service.Track("alice", "https://example.test/slow", _dir);
            var lookUp = service.GetMediaInfoAsync("https://example.test/slow", cancellationToken: tracking.Token);

            await Task.Delay(300);
            Assert.Equal(DownloadService.Cancellation.Cancelled, service.Cancel("alice", "https://example.test/slow", _dir));

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookUp);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"the look-up stopped when cancelled (took {stopwatch.Elapsed})");
        }

        [Fact]
        public async Task ACancelledDownload_StopsAtOnceAndIsNoLongerInProgress()
        {
            WriteStandIn("sleep 30\n");
            var service = NewService();
            var url = "https://example.test/slow";

            var tracking = service.Track("alice", url, _dir);
            var download = service.DownloadMediaFileAsync(url, _dir, null, "video.mp4", tracking.Token);

            await Task.Delay(300);
            Assert.Equal(DownloadService.Cancellation.Cancelled, service.Cancel("alice", url, _dir));

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"the download stopped when cancelled (took {stopwatch.Elapsed})");

            tracking.Dispose();
            Assert.False(service.Running("alice", url, _dir));
        }

        [Fact]
        public void ADownload_IsCancelledByItsOwnerOnly()
        {
            var service = NewService();

            using var tracking = service.Track("alice", "https://example.test/a", "/library/");

            Assert.Equal(DownloadService.Cancellation.NotFound, service.Cancel("bob", "https://example.test/a", "/library/"));
            Assert.False(tracking.Token.IsCancellationRequested);

            Assert.Equal(DownloadService.Cancellation.NotFound, service.Cancel("alice", "https://example.test/b", "/library/"));
            Assert.False(tracking.Token.IsCancellationRequested);

            Assert.Equal(DownloadService.Cancellation.Cancelled, service.Cancel("alice", "https://example.test/a", "/library/"));
            Assert.True(tracking.Token.IsCancellationRequested);
        }

        [Fact]
        public void ADownloadBeingAddedToTheLibrary_IsTooLateToCancel()
        {
            var service = NewService();

            using var tracking = service.Track("alice", "https://example.test/a", "/library/");

            Assert.True(tracking.Seal());
            Assert.Equal(DownloadService.Cancellation.TooLate, service.Cancel("alice", "https://example.test/a", "/library/"));
            Assert.False(tracking.Token.IsCancellationRequested);
        }

        [Fact]
        public void ACancelledDownload_IsNotAddedToTheLibrary()
        {
            var service = NewService();

            using var tracking = service.Track("alice", "https://example.test/a", "/library/");

            service.Cancel("alice", "https://example.test/a", "/library/");

            Assert.False(tracking.Seal());
        }

        [Fact]
        public void AnOutcome_IsRememberedForItsOwnerOnly()
        {
            var service = NewService();

            service.Remember("alice", "https://example.test/a", "/library/", new DownloadService.Outcome(DownloadService.Outcome.Cancelled));

            Assert.Equal(DownloadService.Outcome.Cancelled, service.Recall("alice", "https://example.test/a", "/library/")?.State);
            Assert.Null(service.Recall("bob", "https://example.test/a", "/library/"));
            Assert.Null(service.Recall("alice", "https://example.test/a", "/library/other/"));
        }

        [Fact]
        public void AnotherAttempt_ForgetsHowTheLastOneEnded()
        {
            var service = NewService();

            service.Remember("alice", "https://example.test/a", "/library/", new DownloadService.Outcome(DownloadService.Outcome.Failed, Reason: "HTTP Error 403"));
            Assert.NotNull(service.Recall("alice", "https://example.test/a", "/library/")?.EndedAt);

            using var tracking = service.Track("alice", "https://example.test/a", "/library/");

            Assert.Null(service.Recall("alice", "https://example.test/a", "/library/"));
        }

        [Fact]
        public void AnOutcome_IsToldThePageInTheNamesItReads()
        {
            // as MVC writes what an action returns
            var json = System.Text.Json.JsonSerializer.Serialize(new DownloadService.Outcome(DownloadService.Outcome.Skipped, "why", "a.mp4", "/library/", "/library/a.mp4", DateTime.UnixEpoch),
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

            using var document = System.Text.Json.JsonDocument.Parse(json);
            var names = document.RootElement.EnumerateObject().Select(property => property.Name).ToList();

            Assert.Equal(["state", "reason", "name", "path", "fullPath", "endedAt"], names);
        }

        [Fact]
        public async Task TheProgress_IsHandledInOrderAndCanBeWaitedFor()
        {
            var handled = new List<int>();
            var progress = new OrderedAsyncProgress<int>(async value =>
            {
                // the first is the slowest, and still handled first
                await Task.Delay(value == 0 ? 200 : 1);
                lock (handled) handled.Add(value);
            });

            for (var i = 0; i < 5; i++) progress.Report(i);

            await progress.DrainAsync();

            Assert.Equal([0, 1, 2, 3, 4], handled);
        }

        [Fact]
        public void TheOutcomes_AreBounded()
        {
            var service = NewService();

            for (var i = 0; i <= DownloadService.MaxOutcomes; i++)
            {
                service.Remember("alice", $"https://example.test/{i}", "/library/", new DownloadService.Outcome(DownloadService.Outcome.Succeeded));
            }

            Assert.Null(service.Recall("alice", "https://example.test/0", "/library/"));
            Assert.NotNull(service.Recall("alice", $"https://example.test/{DownloadService.MaxOutcomes}", "/library/"));
        }

        [Fact]
        public void AFinishedDownload_IsNothingToCancel()
        {
            var service = NewService();

            service.Track("alice", "https://example.test/a", "/library/").Dispose();

            Assert.Equal(DownloadService.Cancellation.NotFound, service.Cancel("alice", "https://example.test/a", "/library/"));
        }

        [Fact]
        public void AFileOrAPage_IsClaimedByOneDownloadAtATime()
        {
            var service = NewService();

            var file = service.ClaimFile("/library/video.mp4");
            var page = service.ClaimPage("alice", "https://example.test/a");

            Assert.NotNull(file);
            Assert.NotNull(page);
            Assert.True(service.IsFileClaimed("/library/video.mp4"));
            Assert.Null(service.ClaimFile("/library/video.mp4"));
            Assert.Null(service.ClaimPage("alice", "https://example.test/a"));

            file!.Dispose();
            page!.Dispose();

            Assert.False(service.IsFileClaimed("/library/video.mp4"));
            Assert.NotNull(service.ClaimFile("/library/video.mp4"));
            Assert.NotNull(service.ClaimPage("alice", "https://example.test/a"));
        }

        [Fact]
        public void APage_IsClaimedForItsOwnerOnly()
        {
            var service = NewService();

            using var alice = service.ClaimPage("alice", "https://example.test/a");

            // another user's download of the same page is neither refused nor told of the first
            using var bob = service.ClaimPage("bob", "https://example.test/a");

            Assert.NotNull(alice);
            Assert.NotNull(bob);
        }

        [Fact]
        public void AFile_IsClaimedHoweverItsPathIsSpelt()
        {
            var service = NewService();

            using var claim = service.ClaimFile("/library/alice/video.mp4");

            Assert.True(service.IsFileClaimed("/library/alice//video.mp4"));
            Assert.Null(service.ClaimFile("/library/alice/./video.mp4"));
        }

        // The same file to a Mac, to Windows or to a network share, which a claim of the one spelling
        // must keep the other from
        [Fact]
        public void AFile_IsClaimedWhateverTheCaseOrTheCompositionOfItsLetters()
        {
            var service = NewService();

            using var claim = service.ClaimFile("/library/alice/Caf\u00e9.mp4");

            Assert.True(service.IsFileClaimed("/library/alice/caf\u00e9.MP4"));
            Assert.True(service.IsFileClaimed("/library/alice/Cafe\u0301.mp4"));
            Assert.Null(service.ClaimFile("/library/alice/CAFE\u0301.mp4"));
            Assert.False(service.IsFileClaimed("/library/alice/Cafe.mp4"));

            // and a name beside it is found for the other
            Assert.Equal("caf\u00e9 (1).MP4", LibraryController.GetUniqueFileName("/library/alice/", "caf\u00e9.MP4", false, service.IsFileClaimed));
        }

        [Fact]
        public async Task TheTemporaryFolder_IsRemovedWithWhatsLeftInIt()
        {
            var service = NewService();
            var temp = Path.Combine(_dir, "temp");
            Directory.CreateDirectory(Path.Combine(temp, "fragments"));
            File.WriteAllText(Path.Combine(temp, "fragments", "fragment"), "x");

            await service.RemoveTempAsync(temp);

            Assert.False(Directory.Exists(temp));
        }

        [Fact]
        public void AUniqueName_LeavesOutTheNamesBeingDownloadedTo()
        {
            var service = NewService();

            using var claim = service.ClaimFile(Path.Combine(_dir, "video.mp4"));

            var name = LibraryController.GetUniqueFileName(_dir, "video.mp4", false, service.IsFileClaimed);

            Assert.Equal("video (1).mp4", name);
        }
    }
}
