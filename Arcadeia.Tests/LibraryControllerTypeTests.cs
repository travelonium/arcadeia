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

using System.Text.Json;
using Moq;
using Xunit;
using SolrNet;
using Arcadeia.Hubs;
using Arcadeia.Solr;
using Arcadeia.Users;
using Arcadeia.Services;
using Arcadeia.Controllers;
using Arcadeia.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests that the type of a file or a folder is what's stored of it however a request spells
    /// it, so that where it is, and what's hidden of it from the users, stay as they were.
    /// </summary>
    public class LibraryControllerTypeTests : IDisposable
    {
        private readonly string _root;
        private readonly string _db;
        private readonly Dictionary<string, Models.MediaContainer> _index = [];
        private readonly Mock<IMediaLibrary> _mediaLibrary = new();
        private readonly Mock<IServiceProvider> _services = new();
        private readonly Mock<IOptionsMonitor<Settings>> _settings = new();
        private readonly LibraryFolders _folders;
        private readonly RestrictionStore _store;
        private readonly RestrictionService _restrictionService;

        public LibraryControllerTypeTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "arcadeia-type-" + Guid.NewGuid().ToString("N")) + "/";
            _db = Path.Combine(Path.GetTempPath(), "arcadeia-type-" + Guid.NewGuid().ToString("N") + ".sqlite");

            var solr = new Mock<ISolrIndexService<Models.MediaContainer>>();
            solr.Setup(m => m.Get("id", It.IsAny<string>())).Returns((string _, string id) => Results(_index.Values.Where(d => d.Id == id)));
            solr.Setup(m => m.Get(It.IsAny<ISolrQuery>(), It.IsAny<ICollection<SortOrder>>()))
                .Returns((ISolrQuery q, ICollection<SortOrder> _) => Results(q switch
                {
                    SolrQueryByField { FieldName: "id" } f => _index.Values.Where(d => d.Id == f.FieldValue),
                    SolrQueryByField { FieldName: "fullPath" } f => _index.Values.Where(d => d.FullPath == f.FieldValue),
                    _ => [],
                }));
            solr.Setup(m => m.Get(It.IsAny<ISolrQuery>())).Returns((ISolrQuery _) => Results(_index.Values));
            solr.Setup(m => m.Update(It.IsAny<Models.MediaContainer>())).Returns((Models.MediaContainer d) => { _index[d.Id!] = d; return true; });
            solr.Setup(m => m.Add(It.IsAny<Models.MediaContainer>())).Returns((Models.MediaContainer d) => { _index[d.Id!] = d; return true; });
            solr.Setup(m => m.Delete(It.IsAny<Models.MediaContainer>())).Returns((Models.MediaContainer d) => _index.Remove(d.Id!));
            solr.Setup(m => m.Count("parent", It.IsAny<string>())).Returns((string _, string id) => _index.Values.Count(d => d.Parent == id));

            _mediaLibrary.Setup(m => m.Index).Returns(solr.Object);
            _services.Setup(m => m.GetService(typeof(IFileSystemService)))
                     .Returns(Mock.Of<IFileSystemService>(m => m.Mounts == new List<FileSystemMount>()));

            // The library of the caller is one folder they were given, which isn't their home, so
            // nothing of it is theirs to rename or move.
            _folders = new LibraryFolders(null, null, null, [_root.TrimEnd('/')], []);
            _mediaLibrary.Setup(m => m.Folders).Returns(_folders);
            _mediaLibrary.Setup(m => m.Contains(It.IsAny<string?>())).Returns((string? p) => _folders.Contains(p));
            _mediaLibrary.Setup(m => m.IsWritable(It.IsAny<string?>(), It.IsAny<bool>())).Returns(false);
            // As MediaLibrary.Find has it: by its id, and in the library by the path stored of it.
            _mediaLibrary.Setup(m => m.Find(It.IsAny<string?>()))
                .Returns((string? id) => (id is not null && _index.TryGetValue(id, out var d) && _folders.Contains(d.FullPath)) ? d : null);
            _mediaLibrary.Setup(m => m.Id).Returns("library");
            _mediaLibrary.Setup(m => m.Type).Returns("Library");
            var locks = new PathLocks();
            _mediaLibrary.Setup(m => m.LockPaths(It.IsAny<string[]>())).Returns((string[] p) => locks.Lock(p));
            _mediaLibrary.Setup(m => m.IsLocked(It.IsAny<string?>())).Returns((string? p) => locks.IsLocked(p));
            _mediaLibrary.Setup(m => m.ClearCache(It.IsAny<string>()));

            var settings = Activator.CreateInstance<Settings>();
            settings.Scanner = new ScannerSettings { Folders = [_root.TrimEnd('/')], WatchedFolders = [], IgnoredPatterns = [] };
            settings.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = false },
            };
            _settings.Setup(m => m.CurrentValue).Returns(settings);

            _store = new RestrictionStore(_db);
            var users = new Mock<IUserStore>();
            users.Setup(m => m.All).Returns(new List<User>());
            var libs = new Mock<IMediaLibraryProvider>();
            var scanner = new Mock<IScannerService>();
            var notifications = new NotificationService(Mock.Of<IHubContext<SignalRHub>>(), Options.Create(settings));
            _restrictionService = new RestrictionService(_store, users.Object, libs.Object, scanner.Object, notifications, NullLogger<RestrictionService>.Instance);
            _services.Setup(m => m.GetService(typeof(RestrictionService))).Returns(_restrictionService);
        }

        public void Dispose() { try { Directory.Delete(_root, true); File.Delete(_db); } catch { } GC.SuppressFinalize(this); }

        private static SolrQueryResults<Models.MediaContainer> Results(IEnumerable<Models.MediaContainer> docs)
        { var r = new SolrQueryResults<Models.MediaContainer>(); r.AddRange(docs.Select(Clone)); return r; }

        private static Models.MediaContainer Clone(Models.MediaContainer d) => new()
        { Id = d.Id, Name = d.Name, Type = d.Type, Parent = d.Parent, ParentType = d.ParentType,
          Parents = d.Parents?.ToArray(), Path = d.Path, FullPath = d.FullPath, Flags = d.Flags?.ToArray() };

        // A folder in the index and on the disk, its path ending in a slash as that of a MediaFolder.
        private Models.MediaContainer AddFolder(string id, Models.MediaContainer? parent, string name)
        {
            var parentPath = parent?.FullPath ?? "/";
            var d = new Models.MediaContainer
            {
                Id = id, Name = name, Type = "Folder",
                Parent = parent?.Id ?? "library",
                ParentType = parent?.Type ?? "Library",
                Parents = parent == null ? ["library"] : [parent.Id!, .. parent.Parents!],
                Path = parentPath, FullPath = parentPath + name + "/", Flags = []
            };
            _index[id] = d;
            Directory.CreateDirectory(d.FullPath);
            return d;
        }

        private Models.MediaContainer AddFile(string id, Models.MediaContainer parent, string name)
        {
            var d = new Models.MediaContainer
            {
                Id = id, Name = name, Type = "Video",
                Parent = parent.Id, ParentType = parent.Type,
                Parents = [parent.Id!, .. parent.Parents!],
                Path = parent.FullPath, FullPath = parent.FullPath + name, Flags = []
            };
            _index[id] = d;
            File.WriteAllText(d.FullPath!, "x");
            return d;
        }

        // The folders down to the root of the library, each in the index.
        private Models.MediaContainer RootChain()
        {
            Models.MediaContainer? p = null;
            var segs = _root.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++) p = AddFolder("f-" + i, p, segs[i]);
            return p!;
        }

        private LibraryController CreateController() =>
            new(_services.Object, _mediaLibrary.Object, _settings.Object, Mock.Of<IThumbnailsDatabase>(),
                new NotificationService(Mock.Of<IHubContext<SignalRHub>>(), Options.Create(_settings.Object.CurrentValue)),
                NullLogger<MediaContainer>.Instance);

        private static Models.MediaContainer FromJson(string json) =>
            JsonSerializer.Deserialize<Models.MediaContainer>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        private Models.MediaContainer AddFolder(string id, Models.MediaContainer? parent, string name, string type)
        {
            var folder = AddFolder(id, parent, name);
            folder.Type = type;
            return folder;
        }

        [Theory]
        [InlineData("Folder")]
        [InlineData("folder")]
        [InlineData("FOLDER")]
        [InlineData("4")]
        public void Patch_WithTheTypeSpelledAnotherWay_LeavesThePathAndWhatIsHidden(string type)
        {
            var shared = AddFolder("shared", RootChain(), "shared");
            var secret = AddFolder("secret", shared, "secret");
            var hidden = LibraryPaths.Normalize(secret.FullPath)!;
            var user = new User { Id = "carol", Username = "carol", PasswordHash = "x", Role = UserRoles.User, Stamp = "s" };

            _store.Set(hidden, [user.Id], []);

            var before = LibraryPaths.Normalize(shared.FullPath);
            var modified = FromJson(JsonSerializer.Serialize(new { id = shared.Id, name = shared.Name, path = shared.Path, type }));
            var result = CreateController().Patch(modified, shared.FullPath!.TrimStart('/'));

            Assert.IsType<OkObjectResult>(result);
            Assert.Equal("Folder", _index["shared"].Type);
            Assert.Equal(before, LibraryPaths.Normalize(_index["shared"].FullPath));
            Assert.NotNull(_store.Of(hidden));
            Assert.Contains(hidden, _store.HiddenFrom(user));
            Assert.False((_folders with { Hidden = _store.HiddenFrom(user) }).Contains(hidden));
        }

        [Theory]
        [InlineData("Video")]
        [InlineData("video")]
        [InlineData("Library")]
        [InlineData("Unknown")]
        [InlineData("6")]
        [InlineData("99")]
        [InlineData("-1")]
        [InlineData("Folder,Video")]
        [InlineData("nothing")]
        public void Patch_WithAnotherType_IsRefused(string type)
        {
            var shared = AddFolder("shared", RootChain(), "shared");
            var secret = AddFolder("secret", shared, "secret");
            var hidden = LibraryPaths.Normalize(secret.FullPath)!;

            _store.Set(hidden, ["carol"], []);

            var modified = FromJson(JsonSerializer.Serialize(new { id = shared.Id, name = shared.Name, path = shared.Path, type }));
            var result = CreateController().Patch(modified, shared.FullPath!.TrimStart('/'));

            Assert.Equal(400, (result as ObjectResult)?.StatusCode);
            Assert.Equal("Folder", _index["shared"].Type);
            Assert.Equal(shared.FullPath, _index["shared"].FullPath);
            Assert.NotNull(_store.Of(hidden));
        }

        [Theory]
        [InlineData("folder")]
        [InlineData("4")]
        public void FullPath_OfWhatIsInAFolderStoredWithItsTypeSpelledAnotherWay_HasTheFolderInIt(string type)
        {
            var shared = AddFolder("shared", RootChain(), "shared", type);
            var inner = AddFolder("inner", shared, "inner");

            using var folder = new MediaFolder(NullLogger<MediaContainer>.Instance, _services.Object, _settings.Object, Mock.Of<IThumbnailsDatabase>(), _mediaLibrary.Object, id: "inner");

            // Nothing of it is to be written back as it goes
            folder.Skipped = true;

            Assert.Equal(LibraryPaths.Normalize(inner.FullPath), LibraryPaths.Normalize(folder.FullPath));
        }
    }
}
