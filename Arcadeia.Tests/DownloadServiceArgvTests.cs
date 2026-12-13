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
using Arcadeia.Services;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    // The URL, path and output template a caller influences must each reach yt-dlp as exactly one
    // argv entry, so a quote or a leading '-' in them can't turn into further yt-dlp options.
    public class DownloadServiceArgvTests : IDisposable
    {
        // Under the test's own base directory, not the temp dir, so the stand-in script sits on an
        // executable mount even when TMPDIR is mounted noexec (as a sandbox may do).
        private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "arcadeia-ytdlp-" + Guid.NewGuid().ToString("N"));
        private readonly string _log;

        public DownloadServiceArgvTests()
        {
            Directory.CreateDirectory(_dir);
            _log = Path.Combine(_dir, "argv.log");

            var script = Path.Combine(_dir, "yt-dlp");
            // Record each argument on its own line, then print the two lines GetMediaInfoAsync parses.
            File.WriteAllText(script,
                "#!/bin/sh\n" +
                "for a in \"$@\"; do printf '%s\\n' \"$a\" >> \"" + _log + "\"; done\n" +
                "echo 'https://example.test/page'\n" +
                "echo 'file.mp4'\n" +
                "exit 0\n");
            // The tests run on Linux/macOS; the stand-in needs the executable bit.
#pragma warning disable CA1416 // SetUnixFileMode is unsupported on Windows, which these tests never run on.
            File.SetUnixFileMode(script,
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

        private DownloadService NewService(params string[] options)
        {
            var s = Activator.CreateInstance<Settings>();
            s.YtDlp = new YtDlpSettings { Path = _dir, Options = [.. options] };

            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(s);

            return new DownloadService(settings.Object, NullLogger<DownloadService>.Instance);
        }

        [Fact]
        public async Task AQuoteInTheUrlOrTemplate_StaysOneArgumentAndAddsNoOptions()
        {
            var service = NewService("--no-playlist");

            // Both values carry an injection attempt; neither may become its own option.
            string url = "https://example.test/v\" --exec \"touch /tmp/pwned";
            string template = "%(title)s\" --exec \"touch /tmp/pwned";

            await service.GetMediaInfoAsync(url, template);

            var args = File.Exists(_log) ? File.ReadAllLines(_log) : [];

            // '--' is present and the url is the single, verbatim entry right after it, with nothing following.
            int end = Array.IndexOf(args, "--");
            Assert.True(end >= 0, "the '--' end-of-options marker is present");
            Assert.Equal(url, args[end + 1]);
            Assert.Equal(args.Length, end + 2);

            // The template is one verbatim entry, right after '-o'.
            int o = Array.IndexOf(args, "-o");
            Assert.True(o >= 0);
            Assert.Equal(template, args[o + 1]);

            // The admin option survived as its own entry; the injected '--exec' never became one.
            Assert.Contains("--no-playlist", args);
            Assert.DoesNotContain("--exec", args);
            Assert.DoesNotContain("touch /tmp/pwned", args);
        }

        [Fact]
        public async Task AQuotedOptionValueWithASpace_StaysOneArgument()
        {
            // An admin option whose value holds a space, written quoted in one list entry, must reach
            // yt-dlp as a single argument (quotes removed), as it did when options were one joined,
            // shell-tokenised string.
            var service = NewService("--add-header \"User-Agent: Mozilla 5.0\"");

            await service.GetMediaInfoAsync("https://example.test/v");

            var args = File.Exists(_log) ? File.ReadAllLines(_log) : [];
            Assert.Contains("--add-header", args);
            Assert.Contains("User-Agent: Mozilla 5.0", args);
        }

        [Fact]
        public async Task AUrlThatStartsWithADash_IsNotReadAsAnOption()
        {
            var service = NewService();

            string url = "--config-locations=/tmp/evil.conf";

            await service.GetMediaInfoAsync(url);

            var args = File.Exists(_log) ? File.ReadAllLines(_log) : [];
            int end = Array.IndexOf(args, "--");
            Assert.True(end >= 0);
            Assert.Equal(url, args[end + 1]);                 // one entry, after '--'
            Assert.Equal(args.Length, end + 2);
        }
    }
}
