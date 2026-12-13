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
using System.Diagnostics;
using Arcadeia;

namespace Arcadeia.Tests
{
    // Proves Tools.Quote produces a token that ProcessStartInfo.Arguments (parsed by the runtime's
    // own Windows-style rules, the same on Linux) turns back into exactly one argv entry, so a value
    // with spaces, quotes or backslashes cannot end its quoting and add further arguments.
    public class ToolsQuoteTests : IDisposable
    {
        private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "arcadeia-argv-" + Guid.NewGuid().ToString("N"));
        private readonly string _script;

        public ToolsQuoteTests()
        {
            Directory.CreateDirectory(_dir);
            _script = Path.Combine(_dir, "argv-echo");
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

        private List<string> RunArgv(string arguments)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _script,
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            };
            process.Start();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(10000);

            var args = new List<string>();
            foreach (var line in output.Split('\n'))
            {
                if (line.StartsWith("ARG[") && line.EndsWith("]"))
                    args.Add(line[4..^1]);
            }
            return args;
        }

        [Theory]
        [InlineData("/media/videos/clip.mkv")]
        [InlineData("/home/alice/in.mp4\" -y -f mpegts \"/tmp/out/clip.mp4")]
        [InlineData("/home/alice/My Clips/clip.mkv")]
        [InlineData("a\"b")]
        [InlineData("a\"\"b")]
        [InlineData("ends-with-backslash\\")]
        [InlineData("back\\\"slash-quote")]
        [InlineData("a\tb")]
        public void AQuotedPath_ArrivesAsExactlyOneArgumentBetweenFlags(string path)
        {
            // Mirrors the real builders: the path is quoted and sits between other flags.
            var args = RunArgv("-i " + Tools.Quote(path) + " -f mpegts");

            Assert.Equal(["-i", path, "-f", "mpegts"], args);
        }
    }
}
