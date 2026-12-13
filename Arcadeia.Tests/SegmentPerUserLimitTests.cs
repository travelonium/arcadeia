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
using System.Reflection;
using System.Runtime.CompilerServices;
using Arcadeia.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Arcadeia.Tests
{
    // One user's segment requests must not take every transcoding slot nor pile up unbounded waiters,
    // each of which holds a request thread. This drives the real VideoFile.TranscodeSegments with a
    // stand-in ffmpeg that sleeps then writes a byte and
    // asserts the per-user waiter bound refuses a flood at once instead of queuing it, while leaving
    // another user's playback unaffected. The limits are keyed by library core and on when auth is.
    public class SegmentPerUserLimitTests
    {
        private static readonly MethodInfo Transcode = typeof(VideoFile).GetMethod("TranscodeSegments", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly int Bound = (int)typeof(VideoFile).GetField("PerUserSegmentWaiters", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

        private static VideoFile Make(string directory, string core)
        {
            var settings = (Settings)RuntimeHelpers.GetUninitializedObject(typeof(Settings));
            settings.FFmpeg = new FFmpegSettings { Path = directory, TimeoutMilliseconds = 60000 };
            settings.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = true },
            };

            var monitor = new Mock<IOptionsMonitor<Settings>>();
            monitor.Setup(x => x.CurrentValue).Returns(settings);

            var library = new Mock<IMediaLibrary>();
            library.Setup(m => m.Core).Returns(core);

            var video = (VideoFile)RuntimeHelpers.GetUninitializedObject(typeof(VideoFile));
            typeof(MediaContainer).GetField("Settings", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(video, monitor.Object);
            typeof(MediaContainer).GetField("Logger", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(video, NullLogger<MediaContainer>.Instance);
            typeof(MediaContainer).GetField("MediaLibrary", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(video, library.Object);

            return video;
        }

        private static byte[]? Call(VideoFile video, CancellationToken token = default)
            => (byte[]?)Transcode.Invoke(video, [new[] { "-standin" }, 0, 10.0, token]);

        private static string StandIn(double holdSeconds)
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "seg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "ffmpeg");
            File.WriteAllText(file, "#!/bin/sh\nsleep " + holdSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\nprintf x\n");
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return directory;
        }

        [Fact]
        public void OneUsersFloodIsRefusedAtTheWaiterBound_AnotherUserIsUnaffected()
        {
            // Flood holders hold on a long sleep, so none finishes and frees the count during the check;
            // they're killed when the token is cancelled (FFmpeg kills its process tree). The other user
            // gets a brief stand-in so its one call completes quickly.
            string floodDirectory = StandIn(30.0);
            string otherDirectory = StandIn(0.1);
            const string core = "u_flood";

            using var source = new CancellationTokenSource();
            var holders = new List<Thread>();

            // Start more than the bound: the surplus calls are themselves refused (they return before
            // registering), so exactly the bound's worth stay in flight however registration interleaves.
            for (var i = 0; i < Bound + 4; i++)
            {
                var thread = new Thread(() => Call(Make(floodDirectory, core), source.Token)) { IsBackground = true };
                thread.Start();
                holders.Add(thread);
            }

            Thread.Sleep(800);

            // The next call for the same user is refused at once, not queued behind the holders.
            var watch = Stopwatch.StartNew();
            byte[]? refused = Call(Make(floodDirectory, core));
            double elapsed = watch.Elapsed.TotalSeconds;

            Assert.Null(refused);
            Assert.True(elapsed < 1.0, $"a flooded call waited {elapsed:F2}s instead of being refused at once");

            // A different user transcodes normally: the ceiling is per user, not shared.
            Assert.NotNull(Call(Make(otherDirectory, "u_other")));

            source.Cancel();

            foreach (var thread in holders) thread.Join();
        }
    }
}
