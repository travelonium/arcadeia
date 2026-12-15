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
using Moq;
using SolrNet;
using Arcadeia.Solr;
using Xunit;
using Arcadeia.Services;
using Arcadeia.Controllers;
using Arcadeia.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests that a user can cancel their own URL downloads only, and only until they're being added
    /// to the library.
    /// </summary>
    public class DownloadsControllerTests : IDisposable
    {
        private const string Home = "/library/alice/";
        private const string Url = "https://example.test/video";

        private readonly DownloadService _service;
        // the files of the library downloaded from a URL, as the index has them
        private readonly List<Models.MediaContainer> _indexed = [];
        private readonly string _files = Path.Combine(Path.GetTempPath(), "arcadeia-downloads-" + Guid.NewGuid().ToString("N"));
        private readonly Mock<IOptionsMonitor<Settings>> _settings = new();

        public DownloadsControllerTests()
        {
            var s = Activator.CreateInstance<Settings>();
            s.YtDlp = new YtDlpSettings { Options = [] };
            s.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = true },
            };
            _settings.Setup(m => m.CurrentValue).Returns(s);
            _service = new DownloadService(_settings.Object, NullLogger<DownloadService>.Instance);
            Directory.CreateDirectory(_files);
        }

        public void Dispose()
        {
            Directory.Delete(_files, true);
            GC.SuppressFinalize(this);
        }

        /// <summary>A file of the library downloaded from the URL, there on the disk.</summary>
        private void Indexed(string folder, string[]? flags = null, DateTime? added = null)
        {
            var fullPath = Path.Combine(_files, "video.mp4");
            File.WriteAllText(fullPath, "x");
            _indexed.Add(new Models.MediaContainer { Name = "video.mp4", Path = folder, FullPath = fullPath, Flags = flags, DateAdded = added });
        }

        private DownloadsController Controller(string core)
        {
            var lib = new Mock<IMediaLibrary>();
            lib.Setup(m => m.Core).Returns(core);
            // only alice's home may be written to by the caller
            lib.Setup(m => m.IsWritable(It.IsAny<string?>(), It.IsAny<bool>())).Returns((string? p, bool _) => p == Home);
            lib.Setup(m => m.Contains(It.IsAny<string?>())).Returns(true);
            var index = new Mock<ISolrIndexService<Models.MediaContainer>>();
            index.Setup(m => m.Get("url", Url)).Returns(() => { var results = new SolrQueryResults<Models.MediaContainer>(); results.AddRange(_indexed); return results; });
            lib.Setup(m => m.Index).Returns(index.Object);

            var services = new Mock<IServiceProvider>();
            services.Setup(m => m.GetService(typeof(IDownloadService))).Returns(_service);

            var controller = new DownloadsController(services.Object, lib.Object, _settings.Object, NullLogger<MediaContainer>.Instance);
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, core), new Claim(ClaimTypes.Role, Arcadeia.Users.UserRoles.User)], "Test");
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
            return controller;
        }

        private static int? Status(IActionResult result) => (result as IStatusCodeActionResult)?.StatusCode;

        [Fact]
        public void TheOwner_CancelsTheirDownload()
        {
            using var tracking = _service.Track("alice", Url, Home);

            Assert.Equal(204, Status(Controller("alice").Cancel(Url, Home)));
            Assert.True(tracking.Token.IsCancellationRequested);
        }

        [Fact]
        public void AnotherUser_CannotCancelIt()
        {
            using var tracking = _service.Track("alice", Url, Home);

            Assert.Equal(404, Status(Controller("bob").Cancel(Url, Home)));
            Assert.False(tracking.Token.IsCancellationRequested);
        }

        [Fact]
        public void AFolderTheCallerMayNotWriteTo_IsRefused()
        {
            using var tracking = _service.Track("alice", Url, "/library/bob/");

            Assert.Equal(404, Status(Controller("alice").Cancel(Url, "/library/bob/")));
            Assert.False(tracking.Token.IsCancellationRequested);
        }

        [Fact]
        public void ADownloadBeingAddedToTheLibrary_IsAConflict()
        {
            using var tracking = _service.Track("alice", Url, Home);
            tracking.Seal();

            Assert.Equal(409, Status(Controller("alice").Cancel(Url, Home)));
        }

        private static DownloadService.Outcome? Outcome(IActionResult result) => (result as OkObjectResult)?.Value as DownloadService.Outcome;

        [Fact]
        public void ARunningDownload_IsSaidToBeRunning()
        {
            using var tracking = _service.Track("alice", Url, Home);

            Assert.Equal("running", Outcome(Controller("alice").Status(Url, Home))?.State);
        }

        [Fact]
        public void AnEndedDownload_IsToldHowItEnded()
        {
            _service.Track("alice", Url, Home).Dispose();
            _service.Remember("alice", Url, Home, new DownloadService.Outcome(DownloadService.Outcome.Failed, Reason: "HTTP Error 403"));

            var outcome = Outcome(Controller("alice").Status(Url, Home));

            Assert.Equal(DownloadService.Outcome.Failed, outcome?.State);
            Assert.Equal("HTTP Error 403", outcome?.Reason);
        }

        [Fact]
        public void AnotherUsersDownload_IsNotTold()
        {
            using var tracking = _service.Track("alice", Url, Home);
            _service.Remember("alice", Url, Home, new DownloadService.Outcome(DownloadService.Outcome.Succeeded));

            Assert.Equal(404, Status(Controller("bob").Status(Url, Home)));
        }

        [Fact]
        public void ADownloadForgottenSince_IsToldByTheFileOfTheLibraryDownloadedFromIt()
        {
            Indexed(Home);

            var outcome = Outcome(Controller("alice").Status(Url, Home));

            Assert.Equal(DownloadService.Outcome.Succeeded, outcome?.State);
            Assert.Equal("video.mp4", outcome?.Name);
        }

        [Fact]
        public void ADownloadForgottenSince_WhoseFileIsElsewhere_WasSkipped()
        {
            Indexed("/library/alice/other/");

            Assert.Equal(DownloadService.Outcome.Skipped, Outcome(Controller("alice").Status(Url, Home))?.State);
        }

        [Fact]
        public void ADownloadForgottenSince_IsNotToldByADeletedFile()
        {
            Indexed(Home, ["Deleted"]);

            Assert.Equal(404, Status(Controller("alice").Status(Url, Home)));
        }

        // The page tells the file of an earlier download of the URL from that of the attempt it asks
        // after by when the file was added, as it does with how an earlier attempt ended.
        [Fact]
        public void ADownloadForgottenSince_IsToldWithWhenItsFileWasAdded()
        {
            var added = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Unspecified);
            Indexed(Home, added: added);

            var outcome = Outcome(Controller("alice").Status(Url, Home));

            Assert.Equal(DateTime.SpecifyKind(added, DateTimeKind.Utc), outcome?.EndedAt);
            Assert.Equal(DateTimeKind.Utc, outcome?.EndedAt?.Kind);
        }

        [Fact]
        public void ADownloadNothingIsKnownOf_IsNotFound()
        {
            Assert.Equal(404, Status(Controller("alice").Status(Url, Home)));
        }

        [Fact]
        public void NoDownload_IsNotFound()
        {
            Assert.Equal(404, Status(Controller("alice").Cancel(Url, Home)));
        }
    }
}
