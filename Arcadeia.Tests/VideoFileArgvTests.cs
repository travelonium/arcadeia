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
using System.Text;
using Arcadeia;
using Arcadeia.Configuration;

namespace Arcadeia.Tests
{
    // A media path that holds a double quote and spaces must reach ffmpeg/ffprobe as exactly one
    // argument through the real VideoFile.FFmpeg runner, whatever the argument builder produced.
    public class VideoFileArgvTests : IDisposable
    {
        private const string Evil = "/home/alice/in.mp4\" -y -f mpegtsX \"/tmp/outside/evil.mp4";

        private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "arcadeia-ffmpeg-" + Guid.NewGuid().ToString("N"));
        private readonly string _script;

        public VideoFileArgvTests()
        {
            Directory.CreateDirectory(_dir);
            _script = Path.Combine(_dir, "ffmpeg-echo");
            File.WriteAllText(_script, "#!/bin/sh\nfor a in \"$@\"; do printf 'ARG[%s]\\n' \"$a\"; done\n");
#pragma warning disable CA1416 // Unix file mode; these tests run on Linux/macOS only.
            File.SetUnixFileMode(_script,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
#pragma warning restore CA1416
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        private static FFmpegSettings Settings() => new()
        {
            TimeoutMilliseconds = 30000,
            Encoder = new FFmpegTranscoderSettings(),
            Decoder = new FFmpegTranscoderSettings(),
        };

        private List<string> RunBuilt(string[] arguments)
        {
            byte[]? output = VideoFile.FFmpeg(_script, arguments, 10000, output: true);
            var args = new List<string>();
            foreach (var line in Encoding.UTF8.GetString(output ?? []).Split('\n'))
            {
                if (line.StartsWith("ARG[") && line.EndsWith("]"))
                    args.Add(line[4..^1]);
            }
            return args;
        }

        [Fact]
        public void SegmentBuilder_PassesAQuotedPathAsOneArgument()
        {
            var args = RunBuilt(VideoFile.BuildSegmentArguments(Evil, "", 3, 10, 1, 60.0, Settings()));
            Assert.Contains(Evil, args);
        }

        [Fact]
        public void SubtitleBuilder_PassesAQuotedPathAsOneArgument()
        {
            var args = RunBuilt(VideoFile.BuildSubtitleArguments(Evil, 0, [], _dir));
            Assert.Contains(Evil, args);
        }

        [Fact]
        public void KeyframeBuilder_PassesAQuotedPathAsOneArgument()
        {
            var args = RunBuilt(VideoFile.BuildKeyframeArguments(Evil, 60.0, 10));
            Assert.Contains(Evil, args);
        }
    }
}
