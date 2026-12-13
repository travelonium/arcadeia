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

using Moq;
using Xunit;
using Xunit.Abstractions;
using SolrNet;
using ImageMagick;
using Arcadeia.Hubs;
using Arcadeia.Solr;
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
    // Thumbnails stored under a content-derived key must be of the very bytes the key was made from,
    // because every library that holds that content adopts the row as it is. If the file is overwritten
    // while it's processed, the freshly generated row is of bytes that don't match the key and must be
    // discarded; but a row another library already shares (an unchanged file being adopted or backfilled)
    // must never be discarded by one library's overwrite. Uses a real MediaLibrary,
    // PhotoFile and ThumbnailsDatabase, with only the Solr index an in-memory stand-in.
    [Collection("ImageMagick Random Seed")]
    public class ThumbnailKeyRaceTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _root;
        private readonly string _homes;
        private readonly Settings _settings;
        private readonly IOptionsMonitor<Settings> _monitor;
        private readonly ThumbnailsDatabase _database;
        private readonly Mock<IServiceProvider> _services = new();
        private readonly List<IMediaLibrary> _libraries = [];
        private readonly byte[] _x;
        private readonly byte[] _y;
        private readonly string _keyX;
        private readonly string _keyY;

        public ThumbnailKeyRaceTests(ITestOutputHelper output)
        {
            _out = output;
            _root = Path.Combine(Path.GetTempPath(), "thumbnail-key-race-" + Guid.NewGuid().ToString("N"));
            _homes = Path.Combine(_root, "Homes");
            Directory.CreateDirectory(_homes);

            _settings = Activator.CreateInstance<Settings>();
            _settings.Users = new UsersSettings { HomeRoot = _homes };
            _settings.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = true },
            };
            _settings.Scanner = Activator.CreateInstance<ScannerSettings>();
            _settings.Scanner.Folders = [];
            _settings.Scanner.WatchedFolders = [];
            _settings.Scanner.IgnoredPatterns = [];
            _settings.SupportedExtensions = new SupportedExtensionsSettings { Photo = [".png"], Video = [], Audio = [] };
            _settings.Thumbnails = new ThumbnailsSettings
            {
                Database = new ThumbnailsDatabaseSettings { Name = "Thumbnails.sqlite", Path = _root },
                Video = new() { ["t"] = new ThumbnailSettings { Count = 3 } },
                Photo = new()
                {
                    ["large"] = new ThumbnailSettings { Width = 320, Height = 320 },
                    ["small"] = new ThumbnailSettings { Width = 64, Height = 64 },
                },
                Audio = [],
            };
            _monitor = Mock.Of<IOptionsMonitor<Settings>>(m => m.CurrentValue == _settings);
            _database = new ThumbnailsDatabase(_monitor, NullLogger<ThumbnailsDatabase>.Instance);

            var provider = new Mock<IMediaLibraryProvider>();
            provider.Setup(m => m.Complete).Returns(true);
            provider.Setup(m => m.All).Returns(() => _libraries.ToList());

            _services.Setup(m => m.GetService(typeof(IFileSystemService))).Returns(Mock.Of<IFileSystemService>(m => m.Mounts == new List<FileSystemMount>()));
            _services.Setup(m => m.GetService(typeof(ITranscriptionQueue))).Returns(Mock.Of<ITranscriptionQueue>());
            _services.Setup(m => m.GetService(typeof(IMediaLibraryProvider))).Returns(provider.Object);

            // X: the content the other user has too (noise, so it's of some size). Y: plain red.
            using (var x = new MagickImage("plasma:fractal", new MagickReadSettings { Width = 2000, Height = 1500 }) { Format = MagickFormat.Png })
            {
                // Its middle and corners are made blue, so it's told from Y by them whatever the noise is.
                using var patch = new MagickImage(MagickColors.Blue, 400, 400);
                x.Composite(patch, 800, 550, CompositeOperator.Over);
                _x = x.ToByteArray();
            }
            using (var y = new MagickImage(MagickColors.Red, 1900, 1400) { Format = MagickFormat.Png })
            {
                _y = y.ToByteArray();
            }

            _keyX = MediaFile.KeyOfThumbnails(MediaFile.CalculateChecksum(new MemoryStream(_x)), _x.Length)!;
            _keyY = MediaFile.KeyOfThumbnails(MediaFile.CalculateChecksum(new MemoryStream(_y)), _y.Length)!;
        }

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_root, true); } catch { }
            GC.SuppressFinalize(this);
        }

        // ── The stand-in for the Solr core of a user ──────────────────────────────

        private sealed class Core
        {
            public readonly Dictionary<string, Models.MediaContainer> Docs = [];
            public readonly Mock<ISolrIndexService<Models.MediaContainer>> Mock = new();

            public Core(string name)
            {
                Mock.Setup(m => m.Core).Returns(name);
                Mock.Setup(m => m.Get(It.IsAny<ISolrQuery>(), It.IsAny<ICollection<SortOrder>>()))
                    .Returns((ISolrQuery query, ICollection<SortOrder> _) => Results(query is SolrQueryByField field ? By(field.FieldName, field.FieldValue) : []));
                Mock.Setup(m => m.Get(It.IsAny<string>(), It.IsAny<string>()))
                    .Returns((string field, string value) => Results(By(field, value)));
                Mock.Setup(m => m.Count(It.IsAny<string>(), It.IsAny<string>()))
                    .Returns((string field, string value) => By(field, value).Count);
                Mock.Setup(m => m.Add(It.IsAny<Models.MediaContainer>()))
                    .Returns((Models.MediaContainer doc) => { lock (Docs) Docs[doc.Id!] = doc; return true; });
                Mock.Setup(m => m.Update(It.IsAny<Models.MediaContainer>()))
                    .Returns((Models.MediaContainer doc) => { lock (Docs) Docs[doc.Id!] = doc; return true; });
                Mock.Setup(m => m.Delete(It.IsAny<Models.MediaContainer>()))
                    .Returns((Models.MediaContainer doc) => { lock (Docs) return Docs.Remove(doc.Id!); });
            }

            public List<Models.MediaContainer> By(string field, string? value)
            {
                lock (Docs)
                {
                    return [.. Docs.Values.Where(doc => field switch
                    {
                        "id" => doc.Id == value,
                        "fullPath" => doc.FullPath == value,
                        "type" => doc.Type == value,
                        "parent" => doc.Parent == value,
                        "thumbnailsId" => doc.ThumbnailsId == value,
                        _ => false,
                    })];
                }
            }

            private static SolrQueryResults<Models.MediaContainer> Results(IEnumerable<Models.MediaContainer> docs)
            {
                var results = new SolrQueryResults<Models.MediaContainer>();
                results.AddRange(docs);
                return results;
            }
        }

        private (MediaLibrary Library, Core Core, string Home) User(string name, IThumbnailsDatabase? database = null)
        {
            var home = Path.Combine(_homes, name);
            Directory.CreateDirectory(home);
            var core = new Core("u_" + name);
            var folders = new LibraryFolders("id-" + name, home, _homes, [], [home]);
            var library = new MediaLibrary(NullLogger<MediaContainer>.Instance, _services.Object, _monitor, database ?? _database,
                                           core.Mock.Object, new PathLocks(), () => folders, isDefault: false);
            _libraries.Add(library);
            return (library, core, home);
        }

        // ── The thumbnails store as it is, but for telling when the key is first asked for ──

        private sealed class Hooked(IThumbnailsDatabase inner) : IThumbnailsDatabase
        {
            public Action<string>? OnExists;
            public string Path => inner.Path;
            public string FullPath => inner.FullPath;
            public int Count => inner.Count;
            public void Create(string id) => inner.Create(id);
            public bool Exists(string id) { var hook = OnExists; hook?.Invoke(id); return inner.Exists(id); }
            public bool Share(string from, string to) => inner.Share(from, to);
            public List<string> GetIds() => inner.GetIds();
            public int DeleteThumbnails(string id) => inner.DeleteThumbnails(id);
            public byte[] GetThumbnail(string id, int index) => inner.GetThumbnail(id, index);
            public byte[] GetThumbnail(string id, string label) => inner.GetThumbnail(id, label);
            public Task<byte[]> GetThumbnailAsync(string id, int index, CancellationToken cancellationToken) => inner.GetThumbnailAsync(id, index, cancellationToken);
            public Task<byte[]> GetThumbnailAsync(string id, string label, CancellationToken cancellationToken) => inner.GetThumbnailAsync(id, label, cancellationToken);
            public int GetThumbnailsCount(string id) => inner.GetThumbnailsCount(id);
            public string[] GetNullColumns(string id) => inner.GetNullColumns(id);
            public void SetThumbnail(string id, int index, ref byte[] data) => inner.SetThumbnail(id, index, ref data);
            public void SetThumbnail(string id, string label, ref byte[] data) => inner.SetThumbnail(id, label, ref data);
            public void SetJournalMode(string mode) => inner.SetJournalMode(mode);
            public void Checkpoint(string argument = "TRUNCATE") => inner.Checkpoint(argument);
            public void Vacuum() => inner.Vacuum();
        }

        /// <summary>What the thumbnail of a label stored by a key shows: "X" (blue middle), "Y" (red), "none" or "other".</summary>
        private string Shows(string key, string label)
        {
            if (!_database.Exists(key)) return "no-row";
            var data = _database.GetThumbnail(key, label);
            if (data is null || data.Length == 0) return "none";
            try
            {
                using var image = new MagickImage(data);
                var color = image.GetPixels().GetPixel((int)image.Width / 2, (int)image.Height / 2).ToColor()!.ToByteArray();
                if (color[0] > 180 && color[1] < 80 && color[2] < 80) return "Y";
                if (color[2] > 180 && color[0] < 80 && color[1] < 80) return "X";
                return $"other({color[0]},{color[1]},{color[2]})";
            }
            catch (Exception e) { return "undecodable:" + e.GetType().Name; }
        }

        private string Row(string key) => $"large={Shows(key, "large")} small={Shows(key, "small")}";

        /// <summary>A's file is indexed with X in it and rewritten with Y right after the key has been made of X.</summary>
        private (MediaLibrary Library, Core Core, string Home, string File) Poison()
        {
            var hooked = new Hooked(_database);
            var a = User("alice", hooked);
            var file = Path.Combine(a.Home, "photo.png");
            File.WriteAllBytes(file, _x);

            bool done = false;
            hooked.OnExists = id =>
            {
                if (done || id != _keyX) return;
                done = true;
                // What a second upload with conflict=Overwrite does to the path (LibraryController.cs:453-454)
                using var stream = File.Create(file);
                stream.Write(_y);
            };

            using (var first = a.Library.InsertMediaFile(file)) { Assert.NotNull(first); }
            hooked.OnExists = null;

            Assert.True(done);
            return (a.Library, a.Core, a.Home, file);
        }

        [Fact]
        public void AFreshRowOfBytesThatChangedWhileProcessed_IsDiscarded()
        {
            // alice's file holds X when its key is made, then is overwritten with Y as the key is first
            // looked up, so the row freshly stored under key-of-X holds images of Y. That row is this
            // load's own (a forced regenerate of changed content), so it must be discarded, not kept.
            var a = Poison();
            var doc = a.Core.By("fullPath", a.File).Single();

            _out.WriteLine($"key of X = {_keyX}; A thumbnailsId = {doc.ThumbnailsId}; row of key X: {Row(_keyX)}; disk is Y: {File.ReadAllBytes(a.File).AsSpan().SequenceEqual(_y)}");

            Assert.False(_database.Exists(_keyX), "the poisoned, freshly generated row was not discarded");
        }

        [Fact]
        public void ARowAnotherLibraryShares_IsNotDiscardedByAnOverwriteDuringAdoption()
        {
            // bob's unchanged file of X fills the row under key-of-X with real images of X.
            var b = User("bob");
            var fileB = Path.Combine(b.Home, "holiday.png");
            File.WriteAllBytes(fileB, _x);
            using (var first = b.Library.InsertMediaFile(fileB)) { Assert.NotNull(first); }

            Assert.True(_database.Exists(_keyX));
            Assert.Equal("X", Shows(_keyX, "large"));

            // alice's file also holds X, so it adopts bob's row; it's overwritten with Y as the key is
            // first looked up. This load only adopts (it generates nothing of its own), so the row bob
            // shares must be left exactly as he made it, never discarded by alice's overwrite.
            var hooked = new Hooked(_database);
            var alice = User("alice", hooked);
            var fileA = Path.Combine(alice.Home, "photo.png");
            File.WriteAllBytes(fileA, _x);

            bool done = false;
            hooked.OnExists = id =>
            {
                if (done || id != _keyX) return;
                done = true;
                using var stream = File.Create(fileA);
                stream.Write(_y);
            };

            using (var second = alice.Library.InsertMediaFile(fileA)) { Assert.NotNull(second); }
            hooked.OnExists = null;

            _out.WriteLine($"after adoption with a mid-load overwrite: row of key X exists = {_database.Exists(_keyX)}; shows: {Row(_keyX)}");

            Assert.True(_database.Exists(_keyX), "a row another library shares was wrongly discarded");
            Assert.Equal("X", Shows(_keyX, "large"));
            Assert.Equal("X", Shows(_keyX, "small"));
        }
    }
}
