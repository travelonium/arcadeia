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
using Xunit;
using Moq;
using Arcadeia.Configuration;
using Arcadeia.Services;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    // A URL that never answers must not hold a yt-dlp process forever, and reading one of its pipes
    // to the end before the other must not deadlock when the process fills the one left unread.
    public class DownloadServiceBoundsTests : IDisposable
    {
        // Under the test's own base directory, not the temp dir, so the stand-in script sits on an
        // executable mount even when TMPDIR is mounted noexec (as a sandbox may do).
        private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "arcadeia-ytdlp-bounds-" + Guid.NewGuid().ToString("N"));

        public DownloadServiceBoundsTests()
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

        private DownloadService NewService(int lookupTimeout, int downloadTimeout)
        {
            var s = Activator.CreateInstance<Settings>();
            s.YtDlp = new YtDlpSettings
            {
                Path = _dir,
                Options = [],
                LookupTimeoutSeconds = lookupTimeout,
                DownloadTimeoutSeconds = downloadTimeout,
            };

            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(s);

            return new DownloadService(settings.Object, NullLogger<DownloadService>.Instance);
        }

        [Fact]
        public async Task ALookUpThatNeverAnswers_IsGivenUpOnAtTheDeadline()
        {
            // The stand-in would run far longer than the deadline; the look-up must stop at it.
            WriteStandIn("sleep 30\n");
            var service = NewService(lookupTimeout: 1, downloadTimeout: 1);

            var stopwatch = Stopwatch.StartNew();
            var info = await service.GetMediaInfoAsync("https://example.test/slow");
            stopwatch.Stop();

            Assert.Null(info);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20),
                       $"the look-up returned at the deadline, not after the stand-in's sleep (took {stopwatch.Elapsed})");
        }

        [Fact]
        public async Task ADownloadThatNeverAnswers_IsGivenUpOnAndStopsBeingInProgress()
        {
            WriteStandIn("sleep 30\n");
            var service = NewService(lookupTimeout: 1, downloadTimeout: 1);

            string url = "https://example.test/slow";
            string path = _dir;

            var stopwatch = Stopwatch.StartNew();
            var file = await service.DownloadMediaFileAsync(url, path);
            stopwatch.Stop();

            Assert.Null(file);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20),
                       $"the download returned at the deadline, not after the stand-in's sleep (took {stopwatch.Elapsed})");

            // The in-progress record must be cleared even on a time-out, or a reload would think the
            // download is still running and never restart it.
            Assert.False(service.Downloading(url, path), "the in-progress record was cleared");
        }

        [Fact]
        public async Task AFloodOfErrorOutputBeforeAnyOutput_IsDrainedWithoutDeadlock()
        {
            // 100 KB to stderr first fills the pipe (its buffer is tens of KB), so the stand-in blocks
            // on the write until stderr is read. Reading stdout to the end first would then wait for
            // output the stand-in can't produce until its stderr is drained: a deadlock. Both pipes
            // are read at once, so the stand-in finishes and its two stdout lines are parsed.
            WriteStandIn(
                "i=0\n" +
                "while [ $i -lt 100 ]; do printf '%01000d' 0 1>&2; i=$((i+1)); done\n" +
                "echo 'https://example.test/page'\n" +
                "echo 'file.mp4'\n" +
                "exit 0\n");
            var service = NewService(lookupTimeout: 60, downloadTimeout: 60);

            var info = await service.GetMediaInfoAsync("https://example.test/noisy");

            Assert.NotNull(info);
            Assert.Equal("https://example.test/page", info!.WebpageUrl);
            Assert.Equal("file.mp4", info.FileName);
        }
    }
}
