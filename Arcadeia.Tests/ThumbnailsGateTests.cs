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
using SolrNet;
using SolrNet.Commands.Parameters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Arcadeia.Configuration;
using Arcadeia.Controllers;
using Arcadeia.Solr;

namespace Arcadeia.Tests
{
    /// <summary>
    /// The thumbnail image route is gated by Has(), which must make the same decision Find does: it
    /// serves a derived image only while a document that owns the key is still in the caller's library
    /// (in an assigned folder and not hidden). A document left in the index of a folder that's no
    /// longer the caller's must not have its thumbnails served.
    /// </summary>
    public class ThumbnailsGateTests
    {
        private const string Folder = "/library/assigned";

        private static (ThumbnailsController, Mock<IMediaLibrary>) Build(
            Models.MediaContainer? byId, IEnumerable<Models.MediaContainer> byThumbnailsId, bool contains, bool isDefaultLibrary = false)
        {
            var solr = new Mock<ISolrIndexService<Models.MediaContainer>>();
            solr.Setup(m => m.Get("thumbnailsId", It.IsAny<string>()))
                .Returns((string _, string __) => { var r = new SolrQueryResults<Models.MediaContainer>(); r.AddRange(byThumbnailsId); return r; });

            var library = new Mock<IMediaLibrary>();
            library.Setup(m => m.Core).Returns("u_test");
            library.Setup(m => m.Index).Returns(solr.Object);
            library.Setup(m => m.Folders).Returns(new LibraryFolders(null, null, null, [Folder], []));
            library.Setup(m => m.Find(It.IsAny<string?>())).Returns(byId);
            library.Setup(m => m.Contains(It.IsAny<string?>())).Returns(contains);

            var lifetime = new Mock<IHostApplicationLifetime>();
            lifetime.Setup(m => m.ApplicationStopping).Returns(System.Threading.CancellationToken.None);

            var thumbnails = new Mock<IThumbnailsDatabase>();
            thumbnails.Setup(m => m.GetThumbnailAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<System.Threading.CancellationToken>()))
                      .ReturnsAsync(new byte[] { 1, 2, 3, 4 });

            // No cache or restriction store resolved. The library provider is resolved only for the
            // default-library case, where its Default is the very library instance injected here, as
            // MediaLibraryProvider wires it (Default is _libraries[DefaultCore], and For() returns it).
            var services = new Mock<IServiceProvider>();
            services.Setup(m => m.GetService(It.IsAny<Type>())).Returns(null!);

            if (isDefaultLibrary)
            {
                var provider = new Mock<IMediaLibraryProvider>();
                provider.Setup(m => m.Default).Returns(library.Object);
                services.Setup(m => m.GetService(typeof(IMediaLibraryProvider))).Returns(provider.Object);
            }

            var settings = new Mock<IOptionsMonitor<Settings>>();
            settings.Setup(m => m.CurrentValue).Returns(Activator.CreateInstance<Settings>());

            var controller = new ThumbnailsController(NullLogger<MediaContainer>.Instance, services.Object,
                lifetime.Object, thumbnails.Object, settings.Object, library.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };

            return (controller, library);
        }

        private static Models.MediaContainer Doc(string id) => new() { Id = id, FullPath = Folder + "/clip.mp4" };

        [Fact]
        public async Task ThumbnailOfADocumentStillInTheLibrary_IsServed()
        {
            var (controller, _) = Build(byId: null, byThumbnailsId: [Doc("clip")], contains: true);

            Assert.IsType<FileContentResult>(await controller.Index("key-of-content", "0"));
        }

        [Fact]
        public async Task ThumbnailOfADocumentNoLongerInTheLibrary_IsRefused()
        {
            // The document lingers in the index (owner found) but its path is no longer contained.
            var (controller, _) = Build(byId: null, byThumbnailsId: [Doc("clip")], contains: false);

            Assert.IsType<NotFoundResult>(await controller.Index("key-of-content", "0"));
        }

        [Fact]
        public async Task ThumbnailOfADocumentFoundById_IsServed()
        {
            // Find already applies the containment check, so a hit by id is enough on its own.
            var (controller, _) = Build(byId: Doc("key-of-content"), byThumbnailsId: [], contains: true);

            Assert.IsType<FileContentResult>(await controller.Index("key-of-content", "0"));
        }

        [Fact]
        public async Task ThumbnailWithNoOwningDocument_IsRefused()
        {
            var (controller, _) = Build(byId: null, byThumbnailsId: [], contains: true);

            Assert.IsType<NotFoundResult>(await controller.Index("key-of-content", "0"));
        }

        [Fact]
        public async Task ThumbnailOfADefaultLibraryDocument_IsServed_WithoutContainment()
        {
            // The default library holds everything, so a key owned by any document is served even
            // when Contains is false. This guards the auth-off path, where the injected library is
            // the provider's Default: if they were not reference-equal, these thumbnails would 404.
            var (controller, _) = Build(byId: null, byThumbnailsId: [Doc("clip")], contains: false, isDefaultLibrary: true);

            Assert.IsType<FileContentResult>(await controller.Index("key-of-content", "0"));
        }
    }
}
