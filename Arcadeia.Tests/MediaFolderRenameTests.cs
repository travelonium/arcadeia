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
using SolrNet;
using Arcadeia.Hubs;
using Arcadeia.Solr;
using Arcadeia.Services;
using Arcadeia.Controllers;
using Arcadeia.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    // The images made up for the tests come of a seed that is set for all of ImageMagick at once,
    // so the classes making them up aren't run at the same time.
    [Collection("ImageMagick Random Seed")]
    public class MediaFolderRenameTests : IDisposable
    {
        private readonly string _root;
        private readonly Dictionary<string, Models.MediaContainer> _index = [];
        private readonly Mock<IMediaLibrary> _mediaLibrary = new();
        private readonly Mock<IServiceProvider> _services = new();
        private readonly Mock<IOptionsMonitor<Settings>> _settings = new();
        private readonly List<ISolrQuery> _queries = [];
        private readonly PathLocks _locks = new();
        private bool _failBatchUpdates = false;
        private bool _failUpdates = false;
        private Action? _duringBatchUpdate;

        public MediaFolderRenameTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "arcadeia-tests-" + Guid.NewGuid().ToString("N")) + "/";

            // An in-memory Solr index that only supports the queries a folder rename makes.
            var solr = new Mock<ISolrIndexService<Models.MediaContainer>>();
            solr.Setup(m => m.Get(It.IsAny<ISolrQuery>(), It.IsAny<ICollection<SortOrder>>()))
                .Returns((ISolrQuery query, ICollection<SortOrder> _) => Results(query switch
                {
                    SolrQueryByField { FieldName: "id" } field => _index.Values.Where(doc => doc.Id == field.FieldValue),
                    SolrQueryByField { FieldName: "fullPath" } field => _index.Values.Where(doc => doc.FullPath == field.FieldValue),
                    _ => [],
                }));
            solr.Setup(m => m.Get(It.IsAny<ISolrQuery>()))
                .Returns((ISolrQuery query) => { _queries.Add(query); return Results(_index.Values); });
            solr.Setup(m => m.Update(It.IsAny<Models.MediaContainer>()))
                .Returns((Models.MediaContainer doc) =>
                {
                    if (_failUpdates) return false;
                    _index[doc.Id!] = doc;
                    return true;
                });
            solr.Setup(m => m.Count("parent", It.IsAny<string>()))
                .Returns((string _, string id) => _index.Values.Count(doc => doc.Parent == id));
            solr.Setup(m => m.Delete(It.IsAny<Models.MediaContainer>()))
                .Returns((Models.MediaContainer doc) => _index.Remove(doc.Id!));
            solr.Setup(m => m.Add(It.IsAny<Models.MediaContainer>()))
                .Returns((Models.MediaContainer doc) => { _index[doc.Id!] = doc; return true; });
            solr.Setup(m => m.Update(It.IsAny<IEnumerable<Models.MediaContainer>>()))
                .Returns((IEnumerable<Models.MediaContainer> docs) =>
                {
                    // Simulate e.g. the scanner loading things while the index is being updated.
                    _duringBatchUpdate?.Invoke();
                    if (_failBatchUpdates) return false;
                    foreach (var doc in docs) _index[doc.Id!] = doc;
                    return true;
                });

            // The containers are stored in the index of their library
            _mediaLibrary.Setup(m => m.Index).Returns(solr.Object);

            _services.Setup(m => m.GetService(typeof(IFileSystemService))).Returns(Mock.Of<IFileSystemService>(m => m.Mounts == new List<FileSystemMount>()));

            // The library is of the one folder, all of which may be changed
            var folders = new LibraryFolders(null, null, null, [_root.TrimEnd('/')], []);
            _mediaLibrary.Setup(m => m.Folders).Returns(folders);
            _mediaLibrary.Setup(m => m.Contains(It.IsAny<string?>())).Returns((string? path) => folders.Contains(path));
            _mediaLibrary.Setup(m => m.IsWritable(It.IsAny<string?>(), It.IsAny<bool>())).Returns((string? path, bool _) => folders.Contains(path));
            _mediaLibrary.Setup(m => m.Find(It.IsAny<string?>())).Returns((string? id) =>
                (id is not null && _index.TryGetValue(id, out var doc) && folders.Contains(doc.FullPath)) ? doc : null);
            _mediaLibrary.Setup(m => m.Id).Returns("library");
            _mediaLibrary.Setup(m => m.Type).Returns("Library");
            _mediaLibrary.Setup(m => m.LockPaths(It.IsAny<string[]>())).Returns((string[] paths) => _locks.Lock(paths));
            _mediaLibrary.Setup(m => m.IsLocked(It.IsAny<string?>())).Returns((string? path) => _locks.IsLocked(path));

            var settings = Activator.CreateInstance<Settings>();
            settings.Scanner = new ScannerSettings { Folders = [_root.TrimEnd('/')], WatchedFolders = [], IgnoredPatterns = [] };
            settings.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = false },
            };
            _settings.Setup(m => m.CurrentValue).Returns(settings);

            // Index the chain of folders leading to the root and then the test content beneath it:
            //   Old/clip.mp4, Old/notes.txt (not indexed), Old/Sub/photo.jpg, Older/other.mp4
            var root = IndexFolders(_root);
            var old = AddFolder("old", root, "Old");
            AddFile("clip", old, "clip.mp4", "Video");
            File.WriteAllText(Path.Combine(old.FullPath!, "notes.txt"), "");
            var sub = AddFolder("sub", old, "Sub");
            AddFile("photo", sub, "photo.jpg", "Photo");
            var older = AddFolder("older", root, "Older");
            AddFile("other", older, "other.mp4", "Video");
        }

        public void Dispose()
        {
            Directory.Delete(_root, true);
            GC.SuppressFinalize(this);
        }

        private static SolrQueryResults<Models.MediaContainer> Results(IEnumerable<Models.MediaContainer> docs)
        {
            var results = new SolrQueryResults<Models.MediaContainer>();
            results.AddRange(docs.Select(Clone));
            return results;
        }

        private static Models.MediaContainer Clone(Models.MediaContainer doc) => new()
        {
            Id = doc.Id, Name = doc.Name, Type = doc.Type, Parent = doc.Parent, ParentType = doc.ParentType,
            Parents = doc.Parents?.ToArray(), Path = doc.Path, FullPath = doc.FullPath, Flags = doc.Flags?.ToArray(),
            Size = doc.Size, DateCreated = doc.DateCreated, DateModified = doc.DateModified, Checksum = doc.Checksum,
            ThumbnailsId = doc.ThumbnailsId,
        };

        private Models.MediaContainer IndexFolders(string path)
        {
            Models.MediaContainer? parent = null;
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++)
            {
                parent = AddFolder("folder-" + i, parent, segments[i]);
            }
            return parent!;
        }

        private Models.MediaContainer AddFolder(string id, Models.MediaContainer? parent, string name)
        {
            var doc = Add(id, parent, name, "Folder");
            doc.FullPath += "/";
            Directory.CreateDirectory(doc.FullPath);
            return doc;
        }

        private Models.MediaContainer AddFile(string id, Models.MediaContainer parent, string name, string type)
        {
            var doc = Add(id, parent, name, type);
            File.WriteAllText(doc.FullPath!, "");
            // Match the file on disk so loading it doesn't trigger any (re)processing.
            var info = new FileInfo(doc.FullPath!);
            doc.Size = info.Length;
            doc.DateCreated = info.CreationTimeUtc;
            doc.DateModified = info.LastWriteTimeUtc;
            return doc;
        }

        private Models.MediaContainer Add(string id, Models.MediaContainer? parent, string name, string type)
        {
            var path = parent?.FullPath ?? "/";
            var doc = new Models.MediaContainer
            {
                Id = id,
                Name = name,
                Type = type,
                Parent = parent?.Id ?? "library",
                ParentType = parent?.Type ?? "Library",
                Parents = parent == null ? ["library"] : [parent.Id!, .. parent.Parents!],
                Path = path,
                FullPath = path + name,
                Flags = [],
            };
            _index[id] = doc;
            return doc;
        }

        private MediaFolder Load(string id) => Load<MediaFolder>(id: id);

        private T Load<T>(string? id = null, string? path = null, IThumbnailsDatabase? thumbnails = null) where T : MediaContainer =>
            (T)Activator.CreateInstance(typeof(T), NullLogger<MediaContainer>.Instance, _services.Object, _settings.Object, thumbnails ?? Mock.Of<IThumbnailsDatabase>(), _mediaLibrary.Object, id, path, null)!;

        private LibraryController CreateController() =>
            new(_services.Object, _mediaLibrary.Object, _settings.Object, Mock.Of<IThumbnailsDatabase>(),
                new NotificationService(Mock.Of<IHubContext<SignalRHub>>(), Options.Create(_settings.Object.CurrentValue)), NullLogger<MediaContainer>.Instance);

        private IActionResult Rename(string id, string name)
        {
            var modified = Clone(_index[id]);
            modified.Name = name;
            return CreateController().Patch(modified, modified.FullPath!.TrimStart('/'));
        }

        private string Old => _root + "Old/";
        private string New => _root + "New/";

        // ── A folder of an id that's not indexed ──────────────────────────────────

        [Fact]
        public void Load_OfAnIdThatIsNotIndexed_IsNeverSavedAsAFolder()
        {
            var count = _index.Count;

            // As the scanner would ask for a folder that was just removed with the one it was in
            using (var folder = Load("gone"))
            {
                Assert.True(folder.Skipped);
            }

            Assert.Equal(count, _index.Count);
        }

        // ── A folder that's gone from the disk ────────────────────────────────────

        [Fact]
        public void Save_OfAFolderThatIsGoneWithFilesIndexedInIt_KeepsItAndThem()
        {
            Directory.Delete(_root + "Older/", true);

            using (var folder = Load("older"))
            {
                Assert.True(folder.Deleted);
            }

            // It's only removed once it's empty, and what's in it is left to be removed on its own
            Assert.True(_index.ContainsKey("older"));
            Assert.True(_index.ContainsKey("other"));
        }

        [Fact]
        public void Save_OfAFolderThatIsGoneWithNothingIndexedInIt_RemovesIt()
        {
            Directory.Delete(_root + "Older/", true);
            _index.Remove("other");

            using (var folder = Load("older"))
            {
                Assert.True(folder.Deleted);
            }

            Assert.False(_index.ContainsKey("older"));
        }

        // ── MediaFolder.Move ──────────────────────────────────────────────────────

        [Fact]
        public void Move_MovesTheWholeFolderIncludingUnindexedFiles()
        {
            using (var folder = Load("old")) folder.Move(_root + "New");

            Assert.False(Directory.Exists(Old));
            Assert.True(File.Exists(New + "clip.mp4"));
            Assert.True(File.Exists(New + "notes.txt"));
            Assert.True(File.Exists(New + "Sub/photo.jpg"));
        }

        [Fact]
        public void Move_UpdatesTheFolderKeepingItsId()
        {
            using (var folder = Load("old"))
            {
                folder.Move(_root + "New");

                Assert.Equal("New", folder.Name);
                Assert.Equal(New, folder.FullPath);
            }

            Assert.Equal("New", _index["old"].Name);
            Assert.Equal(New, _index["old"].FullPath);
        }

        [Fact]
        public void Move_UpdatesThePathsOfAllDescendantsKeepingTheirIds()
        {
            using (var folder = Load("old")) folder.Move(_root + "New");

            Assert.Equal(New, _index["clip"].Path);
            Assert.Equal(New + "clip.mp4", _index["clip"].FullPath);
            Assert.Equal(New, _index["sub"].Path);
            Assert.Equal(New + "Sub/", _index["sub"].FullPath);
            Assert.Equal(New + "Sub/", _index["photo"].Path);
            Assert.Equal(New + "Sub/photo.jpg", _index["photo"].FullPath);
            Assert.Equal(["sub", "old"], _index["photo"].Parents![..2]);
        }

        [Fact]
        public void Move_LeavesSiblingsSharingTheNamePrefixAlone()
        {
            using (var folder = Load("old")) folder.Move(_root + "New");

            Assert.Equal(_root + "Older/", _index["other"].Path);
            Assert.Equal(_root + "Older/other.mp4", _index["other"].FullPath);
        }

        [Fact]
        public void Move_QueriesDescendantsByTheEscapedPathPrefix()
        {
            using (var folder = Load("old")) folder.Move(_root + "New");

            var query = Assert.IsType<SolrQuery>(Assert.Single(_queries));
            Assert.Equal("path:" + string.Concat(Old.Select(c => "/ -".Contains(c) ? "\\" + c : c.ToString())) + "*", query.Query);
        }

        [Fact]
        public void Move_ForgetsTheCachedIdsOfTheOldPath()
        {
            using (var folder = Load("old")) folder.Move(_root + "New");

            _mediaLibrary.Verify(m => m.ClearCache(Old), Times.Once);
        }

        [Fact]
        public void Move_WhenDestinationExists_ThrowsAndChangesNothing()
        {
            using var folder = Load("old");

            Assert.Throws<IOException>(() => folder.Move(_root + "Older"));
            Assert.True(File.Exists(Old + "clip.mp4"));
            Assert.Equal(Old, _index["clip"].Path);
        }

        [Fact]
        public void Move_WhenIndexUpdateFails_RestoresTheFolder()
        {
            _failBatchUpdates = true;
            using var folder = Load("old");

            Assert.Throws<InvalidOperationException>(() => folder.Move(_root + "New"));
            Assert.True(File.Exists(Old + "clip.mp4"));
            Assert.False(Directory.Exists(New));
            Assert.Equal("Old", folder.Name);
        }

        [Fact]
        public void Move_ToAnotherParent_IsNotSupported()
        {
            using var folder = Load("old");

            Assert.Throws<NotSupportedException>(() => folder.Move(_root + "Older/Old"));
            Assert.True(Directory.Exists(Old));
        }

        [Fact]
        public void Move_ChangingOnlyTheCase_Succeeds()
        {
            using (var folder = Load("old")) folder.Move(_root + "OLD");

            Assert.Contains("OLD", Directory.GetDirectories(_root).Select(Path.GetFileName));
            Assert.Equal(_root + "OLD/clip.mp4", _index["clip"].FullPath);
        }

        [Fact]
        public void Move_UnlocksThePathsAfterwards()
        {
            using (var folder = Load("old")) folder.Move(_root + "New");

            Assert.False(_locks.IsLocked(Old));
            Assert.False(_locks.IsLocked(New));
        }

        [Fact]
        public void Move_WhenIndexUpdateFails_UnlocksThePaths()
        {
            _failBatchUpdates = true;
            using var folder = Load("old");

            Assert.Throws<InvalidOperationException>(() => folder.Move(_root + "New"));
            Assert.False(_locks.IsLocked(Old));
            Assert.False(_locks.IsLocked(New));
        }

        [Fact]
        public void Move_ContainerLoadedMidMove_IsSkippedRatherThanDeleted()
        {
            bool? skipped = null, deleted = null;
            _duringBatchUpdate = () =>
            {
                // The index still says the file is in the old folder, which is no longer on disk.
                using var clip = Load<VideoFile>(id: "clip");
                (skipped, deleted) = (clip.Skipped, clip.Deleted);
            };

            using (var folder = Load("old")) folder.Move(_root + "New");

            Assert.True(skipped);
            Assert.False(deleted);
            Assert.Equal(New + "clip.mp4", _index["clip"].FullPath);
        }

        [Fact]
        public void Move_ContainerAddedMidMove_IsSkippedRatherThanDuplicated()
        {
            bool? skipped = null;
            _duringBatchUpdate = () =>
            {
                // The file is already in the new folder on disk but not yet in the index.
                using var clip = Load<VideoFile>(path: New + "clip.mp4");
                skipped = clip.Skipped;
            };

            using (var folder = Load("old")) folder.Move(_root + "New");

            Assert.True(skipped);
            Assert.Equal("clip", Assert.Single(_index.Values, doc => doc.FullPath == New + "clip.mp4").Id);
        }

        // ── MediaFile.Move ────────────────────────────────────────────────────────

        [Fact]
        public void FileMove_RenamesTheFileAndUpdatesTheIndexKeepingItsId()
        {
            using (var clip = Load<VideoFile>(id: "clip"))
            {
                clip.Move(Old + "renamed.mp4");

                // The index is updated as part of the move rather than when the file is disposed.
                Assert.Equal("renamed.mp4", _index["clip"].Name);
                Assert.Equal(Old + "renamed.mp4", _index["clip"].FullPath);
            }

            Assert.False(File.Exists(Old + "clip.mp4"));
            Assert.True(File.Exists(Old + "renamed.mp4"));
        }

        [Fact]
        public void FileMove_ForgetsTheCachedIdAndUnlocksThePaths()
        {
            using (var clip = Load<VideoFile>(id: "clip")) clip.Move(Old + "renamed.mp4");

            _mediaLibrary.Verify(m => m.ClearCache(Old + "clip.mp4"), Times.Once);
            Assert.False(_locks.IsLocked(Old + "clip.mp4"));
            Assert.False(_locks.IsLocked(Old + "renamed.mp4"));
        }

        [Fact]
        public void FileMove_WhenIndexUpdateFails_RestoresTheFile()
        {
            using var clip = Load<VideoFile>(id: "clip");
            _failUpdates = true;

            Assert.Throws<InvalidOperationException>(() => clip.Move(Old + "renamed.mp4"));
            Assert.True(File.Exists(Old + "clip.mp4"));
            Assert.False(File.Exists(Old + "renamed.mp4"));
            Assert.Equal("clip.mp4", clip.Name);
            Assert.False(_locks.IsLocked(Old + "clip.mp4"));
        }

        // ── LibraryController.Patch ───────────────────────────────────────────────

        [Fact]
        public void Patch_RenamesTheFolder()
        {
            var result = Assert.IsType<OkObjectResult>(Rename("old", "New"));

            Assert.Equal(New, Assert.IsType<Models.MediaContainer>(result.Value).FullPath);
            Assert.True(File.Exists(New + "clip.mp4"));
            Assert.Equal(New + "clip.mp4", _index["clip"].FullPath);
        }

        [Theory]
        [InlineData("..")]
        [InlineData("../Escaped")]
        [InlineData("Older/Old")]
        [InlineData("")]
        public void Patch_WithInvalidName_Returns400(string name)
        {
            var result = Assert.IsAssignableFrom<ObjectResult>(Rename("old", name));

            Assert.Equal(400, result.StatusCode);
            Assert.True(File.Exists(Old + "clip.mp4"));
        }

        [Fact]
        public void Patch_WhenNameIsTaken_Returns409()
        {
            var result = Assert.IsAssignableFrom<ObjectResult>(Rename("old", "Older"));

            Assert.Equal(409, result.StatusCode);
            Assert.True(File.Exists(Old + "clip.mp4"));
        }

        [Fact]
        public void Patch_RenamesAFile()
        {
            Assert.IsType<OkObjectResult>(Rename("clip", "renamed.mp4"));

            Assert.True(File.Exists(Old + "renamed.mp4"));
            Assert.Equal(Old + "renamed.mp4", _index["clip"].FullPath);
        }

        [Theory]
        [InlineData("../escaped.mp4")]
        [InlineData("Sub/clip.mp4")]
        public void Patch_WithInvalidFileName_Returns400(string name)
        {
            var result = Assert.IsAssignableFrom<ObjectResult>(Rename("clip", name));

            Assert.Equal(400, result.StatusCode);
            Assert.True(File.Exists(Old + "clip.mp4"));
        }

        [Fact]
        public void Patch_WhenFileNameIsTaken_Returns409()
        {
            File.WriteAllText(Old + "taken.mp4", "");

            var result = Assert.IsAssignableFrom<ObjectResult>(Rename("clip", "taken.mp4"));

            Assert.Equal(409, result.StatusCode);
            Assert.True(File.Exists(Old + "clip.mp4"));
        }

        // ── The fingerprint of a video, which is made of its thumbnails ───────────────────────────

        private static byte[] Frame(int seed)
        {
            ImageMagick.MagickNET.SetRandomSeed((ulong)seed);

            using var image = new ImageMagick.MagickImage("plasma:fractal", new ImageMagick.MagickReadSettings { Width = 480, Height = 272 }) { Format = ImageMagick.MagickFormat.Jpeg };

            return image.ToByteArray();
        }

        // A video of ten minutes whose settings ask for 24 thumbnails through its length.
        private VideoFile Clip(params byte[][] frames)
        {
            _settings.Object.CurrentValue.Thumbnails = new ThumbnailsSettings
            {
                Database = new ThumbnailsDatabaseSettings { Name = "Thumbnails.sqlite", Path = "data" },
                Video = new() { ["Sprite"] = new ThumbnailSettings { Count = 60, Sprite = true }, ["T"] = new ThumbnailSettings { Count = 24 } },
                Photo = [],
                Audio = [],
            };

            var clip = Load<VideoFile>(id: "clip", thumbnails: Thumbnails(frames));

            clip.Duration = 600;

            return clip;
        }

        private static IThumbnailsDatabase Thumbnails(params byte[][] frames)
        {
            var database = new Mock<IThumbnailsDatabase>();

            database.Setup(m => m.GetThumbnailsCount("clip")).Returns(frames.Length);
            database.Setup(m => m.GetThumbnail("clip", It.IsAny<int>())).Returns((string _, int index) => index < frames.Length ? frames[index] : []);

            return database.Object;
        }

        [Fact]
        public void GenerateFingerprint_OfAVideo_IsMadeOfItsThumbnails()
        {
            byte[][] frames = [.. Enumerable.Range(1, 24).Select(Frame)];

            using var clip = Clip(frames);

            Assert.Null(clip.Fingerprint);
            Assert.True(clip.GenerateFingerprint());
            Assert.Equal(MediaFingerprint.Calculate(frames), clip.Fingerprint);
            Assert.Equal(clip.Fingerprint, clip.Model.Fingerprint);
        }

        [Fact]
        public void GenerateFingerprint_OfAVideoWithoutThumbnails_IsLeftToBeTriedAgain()
        {
            using var clip = Clip();

            Assert.False(clip.GenerateFingerprint(force: true));
            Assert.Null(clip.Fingerprint);
        }

        [Fact]
        public void GenerateFingerprint_OfAVideoMissingSomeOfItsThumbnails_IsLeftToBeTriedAgain()
        {
            using var clip = Clip([.. Enumerable.Range(1, 23).Select(Frame)]);

            Assert.False(clip.GenerateFingerprint(force: true));
            Assert.Null(clip.Fingerprint);
        }

        [Theory]
        [InlineData(600, 24)]
        [InlineData(24.9, 24)]
        [InlineData(5.5, 5)]
        [InlineData(0.5, 0)]
        public void CountFrames_IsTheCountOfTheThumbnailsTakenThroughTheVideo(double duration, int expected)
        {
            ThumbnailSettings[] settings = [new() { Width = 480 }, new() { Count = 60, Sprite = true }, new() { Count = 24 }];

            Assert.Equal(expected, VideoFile.CountFrames(settings, duration));
        }

        [Fact]
        public void GenerateFingerprint_OfAVideoThatHasOne_IsOnlyGeneratedAgainWhenForced()
        {
            byte[][] frames = [.. Enumerable.Range(1, 24).Select(Frame)];

            using var clip = Clip(frames);

            clip.Fingerprint = "0123456789abcdef";

            Assert.True(clip.GenerateFingerprint());
            Assert.Equal("0123456789abcdef", clip.Fingerprint);

            Assert.True(clip.GenerateFingerprint(force: true));
            Assert.Equal(MediaFingerprint.Calculate(frames), clip.Fingerprint);
        }

        // ── The fingerprint and the sharpness of a photo, which are made of the photo itself ──────

        private static byte[] Picture(int seed, double blur = 0.0)
        {
            ImageMagick.MagickNET.SetRandomSeed((ulong)seed);

            using var image = new ImageMagick.MagickImage("plasma:fractal", new ImageMagick.MagickReadSettings { Width = 1600, Height = 1200 }) { Format = ImageMagick.MagickFormat.Jpeg, Quality = 90 };

            if (blur > 0.0) image.Blur(0, blur);

            return image.ToByteArray();
        }

        // The photo of the index as the given image file, with a thumbnail of another picture.
        private PhotoFile Photo(byte[] content)
        {
            var doc = _index["photo"];

            File.WriteAllBytes(doc.FullPath!, content);

            // Match the file on disk so loading it doesn't trigger any (re)processing.
            var info = new FileInfo(doc.FullPath!);
            doc.Size = info.Length;
            doc.DateCreated = info.CreationTimeUtc;
            doc.DateModified = info.LastWriteTimeUtc;

            byte[] thumbnail = Picture(9);
            var database = new Mock<IThumbnailsDatabase>();

            database.Setup(m => m.GetThumbnail("photo", It.IsAny<string>())).Returns(thumbnail);
            database.Setup(m => m.GetThumbnail("photo", It.IsAny<int>())).Returns(thumbnail);

            return Load<PhotoFile>(id: "photo", thumbnails: database.Object);
        }

        private static string FingerprintOf(byte[] image)
        {
            using var read = new ImageMagick.MagickImage(image);

            return MediaFingerprint.Calculate(read);
        }

        [Fact]
        public void GenerateFingerprint_OfAPhoto_IsMadeOfThePhotoAndNotOfItsThumbnail()
        {
            byte[] content = Picture(1);

            using var photo = Photo(content);

            Assert.Null(photo.Fingerprint);
            Assert.True(photo.GenerateFingerprint());
            Assert.Equal(FingerprintOf(content), photo.Fingerprint);
            Assert.Equal(photo.Fingerprint, photo.Model.Fingerprint);
        }

        [Fact]
        public void GenerateFingerprint_OfAPhoto_MeasuresItsSharpnessAlongWithIt()
        {
            byte[] content = Picture(1);

            using var photo = Photo(content);

            Assert.True(photo.GenerateFingerprint());
            Assert.Equal(MediaSharpness.Calculate(content), photo.Sharpness);

            // Not read again for it, even when it's forced as it is of a file that has changed.
            File.WriteAllBytes(_index["photo"].FullPath!, Picture(1, blur: 6.0));

            Assert.True(photo.GenerateSharpness(force: true));
            Assert.Equal(MediaSharpness.Calculate(content), photo.Sharpness);
        }

        [Fact]
        public void GenerateFingerprint_OfAPhotoWhoseSharpnessIsKnown_LeavesItUnlessForced()
        {
            byte[] content = Picture(1);

            using var photo = Photo(content);

            photo.Sharpness = 12.5;

            Assert.True(photo.GenerateFingerprint());
            Assert.Equal(12.5, photo.Sharpness);

            Assert.True(photo.GenerateFingerprint(force: true));
            Assert.Equal(MediaSharpness.Calculate(content), photo.Sharpness);
        }

        [Fact]
        public void GenerateSharpness_OfAPhoto_IsMeasuredOfThePhotoAndNotOfItsThumbnail()
        {
            byte[] content = Picture(1);

            using var photo = Photo(content);

            photo.Fingerprint = "0123456789abcdef";

            Assert.Null(photo.Sharpness);
            Assert.True(photo.GenerateSharpness());
            Assert.Equal(MediaSharpness.Calculate(content), photo.Sharpness);
            Assert.Equal(photo.Sharpness, photo.Model.Sharpness);
            Assert.Equal("0123456789abcdef", photo.Fingerprint);
        }

        [Fact]
        public void GenerateSharpness_OfABlurredPhoto_IsClearlyLess()
        {
            using var sharp = Photo(Picture(1));

            Assert.True(sharp.GenerateSharpness());

            double? measured = sharp.Sharpness;

            using var blurred = Photo(Picture(1, blur: 3.0));

            Assert.True(blurred.GenerateSharpness());
            Assert.True(blurred.Sharpness < measured * 0.5, $"{blurred.Sharpness} of the blurred one against {measured}");
        }

        [Fact]
        public void GenerateSharpness_OfAPhotoThatHasIt_IsOnlyMeasuredAgainWhenForced()
        {
            byte[] content = Picture(1);

            using var photo = Photo(content);

            photo.Sharpness = 12.5;

            Assert.True(photo.GenerateSharpness());
            Assert.Equal(12.5, photo.Sharpness);

            Assert.True(photo.GenerateSharpness(force: true));
            Assert.Equal(MediaSharpness.Calculate(content), photo.Sharpness);
        }

        [Fact]
        public void GenerateSharpness_OfAPhotoThatCannotBeRead_IsNotTriedAgain()
        {
            using var photo = Photo([1, 2, 3]);

            Assert.False(photo.GenerateSharpness());
            Assert.Equal(MediaSharpness.None, photo.Sharpness);
        }

        [Fact]
        public void GenerateSharpness_OfAVideo_IsLeftOut()
        {
            using var clip = Clip();

            Assert.False(clip.GenerateSharpness(force: true));
            Assert.Null(clip.Sharpness);
        }

        // The rows of a thumbnails database, which are created, shared and deleted as it's asked.
        private static (IThumbnailsDatabase Database, HashSet<string> Rows) Rows(params string[] ids)
        {
            var rows = new HashSet<string>(ids);
            var database = new Mock<IThumbnailsDatabase>();

            database.Setup(m => m.Exists(It.IsAny<string>())).Returns((string id) => rows.Contains(id));
            database.Setup(m => m.Create(It.IsAny<string>())).Callback((string id) => rows.Add(id));
            database.Setup(m => m.Share(It.IsAny<string>(), It.IsAny<string>())).Returns((string from, string to) => rows.Contains(from) && (rows.Add(to) || true));
            database.Setup(m => m.DeleteThumbnails(It.IsAny<string>())).Returns((string id) => rows.Remove(id) ? 1 : 0);
            database.Setup(m => m.GetNullColumns(It.IsAny<string>())).Returns([]);

            return (database.Object, rows);
        }

        // The libraries there are, of which this is the one, and whether that's all of them.
        private void Libraries(bool complete = true)
        {
            Mock.Get(_mediaLibrary.Object.Index).Setup(m => m.Count("thumbnailsId", It.IsAny<string>()))
                .Returns((string _, string key) => _index.Values.Count(doc => doc.ThumbnailsId == key));

            _services.Setup(m => m.GetService(typeof(IMediaLibraryProvider)))
                .Returns(Mock.Of<IMediaLibraryProvider>(m => m.All == new List<IMediaLibrary> { _mediaLibrary.Object } && m.Complete == complete));
        }

        [Fact]
        public void Thumbnails_StoredByTheId_AreMovedToWhatTheFileHolds_OnceTheIndexIsTold()
        {
            _index["clip"].Checksum = "abc";
            var (database, rows) = Rows("clip");
            Libraries();

            using (var clip = Load<VideoFile>(id: "clip", thumbnails: database))
            {
                Assert.Equal("abc-0", clip.ThumbnailsId);

                // Both are there until the index has been told of where they are now
                Assert.Contains("clip", rows);
                Assert.Contains("abc-0", rows);

                Assert.True(clip.Save());
            }

            Assert.Equal("abc-0", _index["clip"].ThumbnailsId);
            Assert.Equal(["abc-0"], rows);
        }

        [Fact]
        public void Thumbnails_StoredByTheId_AreKept_WhenTheIndexCouldNotBeTold()
        {
            _index["clip"].Checksum = "abc";
            var (database, rows) = Rows("clip");
            Libraries();
            _failUpdates = true;

            using (var clip = Load<VideoFile>(id: "clip", thumbnails: database))
            {
                Assert.False(clip.Save());
            }

            Assert.Null(_index["clip"].ThumbnailsId);
            Assert.Contains("clip", rows);
        }

        [Fact]
        public void Thumbnails_StoredByTheId_AreKept_WhenTheFileIsSavedAsItWasStored()
        {
            _index["clip"].Checksum = "abc";
            var (database, rows) = Rows("clip");
            Libraries();

            using (var clip = Load<VideoFile>(id: "clip", thumbnails: database))
            {
                // As a client that has the file as it was stored changes it, e.g. to flag it
                var modified = Clone(_index["clip"]);
                modified.Flags = ["Favorite"];
                clip.Model = modified;

                Assert.True(clip.Save());
            }

            // The index still has them by the id, which is where they are
            Assert.Null(_index["clip"].ThumbnailsId);
            Assert.Contains("clip", rows);
        }

        [Fact]
        public void Thumbnails_OfAFileAnotherHasToo_AreKept_UntilTheLastOfThemIsDeleted()
        {
            foreach (var id in new[] { "clip", "other" })
            {
                _index[id].Checksum = "abc";
                _index[id].ThumbnailsId = "abc-0";
            }

            var (database, rows) = Rows("abc-0");
            Libraries();

            using (var clip = Load<VideoFile>(id: "clip", thumbnails: database))
            {
                clip.Delete(permanent: true);
                clip.Save();
            }

            Assert.False(_index.ContainsKey("clip"));
            Assert.Contains("abc-0", rows);

            using (var other = Load<VideoFile>(id: "other", thumbnails: database))
            {
                other.Delete(permanent: true);
                other.Save();
            }

            Assert.Empty(rows);
        }

        [Fact]
        public void Thumbnails_SharedByWhatAFileHolds_AreKept_WhenNotEveryLibraryCanBeAsked()
        {
            _index["clip"].Checksum = "abc";
            _index["clip"].ThumbnailsId = "abc-0";

            var (database, rows) = Rows("abc-0");
            Libraries(complete: false);

            using (var clip = Load<VideoFile>(id: "clip", thumbnails: database))
            {
                clip.Delete(permanent: true);
                clip.Save();
            }

            Assert.Contains("abc-0", rows);
        }
    }
}
