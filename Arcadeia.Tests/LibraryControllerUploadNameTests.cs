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
    /// <summary>
    /// Tests that an uploaded file is written in the folder that was checked for it, whatever
    /// the name the client gave it points to.
    /// </summary>
    public class LibraryControllerUploadNameTests : IDisposable
    {
        private readonly string _base, _homes, _alice, _bob, _outside;

        public LibraryControllerUploadNameTests()
        {
            _base = Path.Combine(Path.GetTempPath(), "arcadeia-upload-" + Guid.NewGuid().ToString("N"));
            _homes = Path.Combine(_base, "Homes");
            _alice = Path.Combine(_homes, "alice");
            _bob = Path.Combine(_homes, "bob");
            _outside = Path.Combine(_base, "outside");
            Directory.CreateDirectory(_alice);
            Directory.CreateDirectory(_bob);
            Directory.CreateDirectory(_outside);
        }

        public void Dispose()
        {
            Directory.Delete(_base, true);
            GC.SuppressFinalize(this);
        }

        private LibraryController Controller(string role)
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

            // The library of alice as MediaLibraryProvider makes it: her home watched, in the folder of the homes.
            var folders = new LibraryFolders("alice-id", _alice, _homes, [], [_alice]);
            var lib = new Mock<IMediaLibrary>();
            lib.Setup(m => m.Folders).Returns(folders);
            lib.Setup(m => m.Contains(It.IsAny<string?>())).Returns((string? p) => folders.Contains(p));
            // As MediaLibrary.IsWritable has it.
            lib.Setup(m => m.IsWritable(It.IsAny<string?>(), It.IsAny<bool>())).Returns((string? p, bool priv) =>
            {
                return folders.Contains(p) && (priv || folders.IsHome(p));
            });
            lib.Setup(m => m.GetMediaType(It.IsAny<string>())).Returns((string p) =>
                Path.GetExtension(p).ToLower() == ".mp4" ? MediaContainerType.Video : MediaContainerType.Unknown);
            lib.Setup(m => m.InsertMediaFile(It.IsAny<string>(), It.IsAny<IProgress<float>?>()))
               .Throws(new InvalidOperationException("Not indexed in tests."));

            var controller = new LibraryController(Mock.Of<IServiceProvider>(), lib.Object, settings.Object,
                Mock.Of<IThumbnailsDatabase>(),
                new NotificationService(Mock.Of<IHubContext<SignalRHub>>(), Options.Create(s)),
                NullLogger<MediaContainer>.Instance);

            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "alice-id"),
                new Claim(ClaimTypes.Name, "alice"),
                new Claim(ClaimTypes.Role, role),
            ], "Test");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        // The file as the framework's own multipart reader hands it over.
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
        private static int? Status(IActionResult r) => (r as ObjectResult)?.StatusCode;
        private Task<IActionResult> Upload(string name, string content, bool put = false)
        {
            var controller = Controller(Arcadeia.Users.UserRoles.User);

            return Parse(name, content).ContinueWith(files => put ? controller.Put(files.Result, Route(_alice)) : controller.Post(files.Result, Route(_alice))).Unwrap();
        }

        [Fact]
        public async Task Post_ToTheHomeOfAnother_IsRefused()
        {
            var result = await Controller(Arcadeia.Users.UserRoles.User).Post(await Parse("direct.mp4", "ALICE"), Route(_bob));

            Assert.Equal(400, Status(result));
            Assert.False(File.Exists(Path.Combine(_bob, "direct.mp4")));
        }

        [Fact]
        public async Task Post_WithAPlainName_WritesItInTheFolder()
        {
            await Upload("mine.mp4", "ALICE");

            Assert.Equal("ALICE", File.ReadAllText(Path.Combine(_alice, "mine.mp4")));
        }

        [Fact]
        public async Task Put_WithParentsInTheName_LeavesTheFileOfAnotherAlone()
        {
            var theirs = Path.Combine(_bob, "holiday.mp4");
            File.WriteAllText(theirs, "BOB");

            await Upload("../bob/holiday.mp4", "ALICE", put: true);

            Assert.Equal("BOB", File.ReadAllText(theirs));
            Assert.Equal("ALICE", File.ReadAllText(Path.Combine(_alice, "holiday.mp4")));
        }

        [Fact]
        public async Task Post_WithAnAbsoluteName_WritesItInTheFolder()
        {
            var target = Path.Combine(_outside, "planted.mp4");

            await Upload(target, "ALICE");

            Assert.False(File.Exists(target));
            Assert.Equal("ALICE", File.ReadAllText(Path.Combine(_alice, "planted.mp4")));
        }

        [Fact]
        public async Task Post_WithBackslashesInTheName_IsRefusedRatherThanCutDown()
        {
            if (!OperatingSystem.IsWindows()) File.WriteAllText(Path.Combine(_alice, "clip.mp4"), "KEEP");

            var result = await Upload("..\\bob\\clip.mp4", "ALICE");

            Assert.Empty(Directory.EnumerateFileSystemEntries(_bob));

            if (OperatingSystem.IsWindows())
            {
               // There the backslash is a separator, so only the last part is the name
               Assert.Equal(["clip.mp4"], Directory.EnumerateFileSystemEntries(_alice).Select(Path.GetFileName));
            }
            else
            {
               // Here it's a name character, so the name isn't truncated onto an unrelated file
               Assert.Equal(400, Status(result));
               Assert.Equal("KEEP", File.ReadAllText(Path.Combine(_alice, "clip.mp4")));
            }
        }

        [Theory]
        [InlineData("..")]
        [InlineData(".")]
        [InlineData("../")]
        [InlineData(" ")]
        public async Task Post_WithNoNameLeftOfIt_IsRefused(string name)
        {
            var result = await Upload(name, "ALICE");

            Assert.Equal(400, Status(result));
            Assert.Empty(Directory.EnumerateFileSystemEntries(_alice));
            Assert.Empty(Directory.EnumerateFileSystemEntries(_outside));
        }

        [Fact]
        public async Task Post_DoesNotTellWhetherAFileOfAnotherExists()
        {
            File.WriteAllText(Path.Combine(_bob, "notes.mp4"), "BOB");

            var existing = await Upload("../bob/notes.mp4", "A");
            var missing = await Upload("../bob/absent.mp4", "A");

            Assert.Equal(Status(existing), Status(missing));
            Assert.Equal("BOB", File.ReadAllText(Path.Combine(_bob, "notes.mp4")));
        }
    }
}
