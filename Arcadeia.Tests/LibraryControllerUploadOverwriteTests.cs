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

        private LibraryController Controller()
        {
            var s = Activator.CreateInstance<Settings>();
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
            lib.Setup(m => m.Contains(It.IsAny<string?>())).Returns((string? p) => folders.Contains(p));
            lib.Setup(m => m.IsWritable(It.IsAny<string?>(), It.IsAny<bool>()))
               .Returns((string? p, bool priv) => folders.Contains(p) && (priv || folders.IsHome(p)));
            lib.Setup(m => m.GetMediaType(It.IsAny<string>()))
               .Returns((string p) => Path.GetExtension(p).ToLower() == ".mp4" ? MediaContainerType.Video : MediaContainerType.Unknown);
            // The write has already happened by the time this runs; returning null keeps the action going.
            lib.Setup(m => m.InsertMediaFile(It.IsAny<string>(), It.IsAny<IProgress<float>?>()))
               .Returns((MediaFile?)null);

            var controller = new LibraryController(Mock.Of<IServiceProvider>(), lib.Object, settings.Object,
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
    }
}
