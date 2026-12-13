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
using Arcadeia.Security;
using Arcadeia.Services;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    // yt-dlp, and the ffmpeg it starts, are sent through the egress proxy, so the address checks hold
    // for every connection a download makes and not only for the URL it was given.
    public class DownloadServiceEgressTests : IAsyncLifetime
    {
        private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "arcadeia-ytdlp-egress-" + Guid.NewGuid().ToString("N"));
        private readonly EgressProxy _proxy = new(NullLogger<EgressProxy>.Instance);
        private string Log => Path.Combine(_dir, "argv.log");
        private string Env => Path.Combine(_dir, "env.log");

        public async Task InitializeAsync()
        {
            Directory.CreateDirectory(_dir);

            var script = Path.Combine(_dir, "yt-dlp");
            File.WriteAllText(script,
                "#!/bin/sh\n" +
                "for a in \"$@\"; do printf '%s\\n' \"$a\" >> \"" + Log + "\"; done\n" +
                "printf '%s\\n%s\\n%s\\n' \"$HTTP_PROXY\" \"$HTTPS_PROXY\" \"${NO_PROXY-unset}\" > \"" + Env + "\"\n" +
                "echo 'https://example.test/page'\n" +
                "echo 'file.mp4'\n" +
                "exit 0\n");
#pragma warning disable CA1416 // SetUnixFileMode is unsupported on Windows, which these tests never run on.
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#pragma warning restore CA1416

            await _proxy.StartAsync(CancellationToken.None);
        }

        public async Task DisposeAsync()
        {
            await _proxy.StopAsync(CancellationToken.None);
            _proxy.Dispose();
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private DownloadService NewService(bool allowPrivate = false, params string[] options)
        {
            var s = Activator.CreateInstance<Settings>();
            s.YtDlp = new YtDlpSettings { Path = _dir, Options = [.. options], AllowPrivateNetworkTargets = allowPrivate };

            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(s);

            return new DownloadService(settings.Object, NullLogger<DownloadService>.Instance, _proxy);
        }

        private string[] Args => File.Exists(Log) ? File.ReadAllLines(Log) : [];

        [Fact]
        public async Task TheProxyIsGiven_AfterTheConfiguredOptions_AndInTheEnvironment()
        {
            Environment.SetEnvironmentVariable("NO_PROXY", "*");

            try
            {
                await NewService(false, "--no-playlist").GetMediaInfoAsync("https://example.test/v");
            }
            finally
            {
                Environment.SetEnvironmentVariable("NO_PROXY", null);
            }

            var args = Args;
            var proxy = _proxy.Address!.GetLeftPart(UriPartial.Authority);
            var at = Array.IndexOf(args, "--proxy");

            Assert.True(at > Array.IndexOf(args, "--no-playlist"));
            Assert.Equal(proxy, args[at + 1]);
            Assert.True(at < Array.IndexOf(args, "--"));
            Assert.Equal([proxy, proxy, "unset"], File.ReadAllLines(Env));
        }

        [Fact]
        public async Task ADownloadGoesThroughTheProxyToo()
        {
            await NewService().DownloadMediaFileAsync("https://example.test/v", _dir);

            Assert.Contains("--proxy", Args);
        }

        [Fact]
        public async Task WithPrivateTargetsAllowed_NoProxyIsGiven()
        {
            await NewService(allowPrivate: true).GetMediaInfoAsync("https://example.test/v");

            Assert.DoesNotContain("--proxy", Args);
        }

        [Theory]
        [InlineData("--proxy http://upstream:3128")]
        [InlineData("--proxy=http://upstream:3128")]
        public async Task AnOperatorsOwnProxy_IsKept(string option)
        {
            await NewService(false, option).GetMediaInfoAsync("https://example.test/v");

            Assert.DoesNotContain(_proxy.Address!.GetLeftPart(UriPartial.Authority), Args);
        }

        [Fact]
        public async Task WhileTheProxyIsntRunning_YtDlpIsntRun()
        {
            await _proxy.StopAsync(CancellationToken.None);

            Assert.Null(await NewService().GetMediaInfoAsync("https://example.test/v"));
            Assert.Null(await NewService().DownloadMediaFileAsync("https://example.test/v", _dir));
            Assert.False(File.Exists(Log));
        }
    }
}
