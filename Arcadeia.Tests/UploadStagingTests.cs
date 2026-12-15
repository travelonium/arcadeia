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

using Arcadeia.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests that what an upload or a URL download left behind in a folder of the library, e.g. as the
    /// server was restarted, is removed, and that nothing else is: not one that's in use, not one
    /// written to lately, and nothing that's merely named alike.
    /// </summary>
    public class UploadStagingTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "arcadeia-staging-" + Guid.NewGuid().ToString("N"));
        private static readonly DateTime Old = DateTime.UtcNow - UploadStaging.MaxAge() - TimeSpan.FromHours(1);

        public UploadStagingTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        private string Name() => "." + Guid.NewGuid().ToString("N") + ".upload";

        /// <summary>A staging folder with a file in it, last written to at a time.</summary>
        private string Folder(string name, DateTime written)
        {
            var folder = Path.Combine(_dir, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "clip.mp4"), "x");
            Directory.SetLastWriteTimeUtc(folder, written);
            return folder;
        }

        private int Sweep(params string[] roots) => UploadStaging.Sweep(roots, UploadStaging.MaxAge(), NullLogger.Instance);

        [Fact]
        public void OneLeftBehind_IsRemoved_BeItAFolderOrAFile()
        {
            var folder = Folder(Name(), Old);
            var file = Path.Combine(_dir, Name());
            File.WriteAllText(file, "x");
            File.SetLastWriteTimeUtc(file, Old);

            Assert.Equal(2, Sweep(folder, file));

            Assert.False(Directory.Exists(folder));
            Assert.False(File.Exists(file));
        }

        [Fact]
        public void OneWrittenToLately_IsLeftAlone()
        {
            var folder = Folder(Name(), DateTime.UtcNow - TimeSpan.FromHours(1));

            Assert.Equal(0, Sweep(folder));
            Assert.True(File.Exists(Path.Combine(folder, "clip.mp4")));
        }

        [Fact]
        public void OneInUse_IsLeftAlone_UntilItsLetGoOf()
        {
            var live = UploadStaging.Create(_dir, out var path);
            Directory.CreateDirectory(path);
            Directory.SetLastWriteTimeUtc(path, Old);

            Assert.Equal(0, Sweep(path));
            Assert.True(Directory.Exists(path));

            live.Dispose();

            Assert.Equal(1, Sweep(path));
            Assert.False(Directory.Exists(path));
        }

        [Theory]
        [InlineData("family.upload")]
        [InlineData(".upload")]
        [InlineData(".0123456789abcdef0123456789abcdef.uploads")]
        [InlineData(".0123456789abcdef0123456789abcdeg.upload")]
        [InlineData("0123456789abcdef0123456789abcdef.upload")]
        public void OneMerelyNamedAlike_IsLeftAlone(string name)
        {
            var folder = Folder(name, Old);

            Assert.Null(UploadStaging.Root(Path.Combine(folder, "clip.mp4")));
            Assert.Equal(0, Sweep(folder));
            Assert.True(File.Exists(Path.Combine(folder, "clip.mp4")));
        }

        [Fact]
        public void ALinkNamedAsOne_IsLeftAlone_AndSoIsWhatItLeadsTo()
        {
            var target = Folder("photos", Old);
            var link = Path.Combine(_dir, Name());
            Directory.CreateSymbolicLink(link, target);

            Assert.Equal(0, Sweep(link));
            Assert.True(File.Exists(Path.Combine(target, "clip.mp4")));
        }

        // One a URL download may still be writing to, where it isn't known to be in use, is left
        // alone for as long as the download may take
        [Fact]
        public void OneIsLeftAlone_ForAsLongAsADownloadMayTake()
        {
            var folder = Folder(Name(), Old);

            Assert.Equal(0, UploadStaging.Sweep([folder], UploadStaging.MaxAge(6 * 60 * 60), NullLogger.Instance));
            Assert.True(Directory.Exists(folder));
        }

        // As a scan goes through the files of a folder: those being put together aren't scanned, and
        // what was left behind of them is removed, in the library being scanned alone.
        [Fact]
        public void AScan_LeavesOutWhatsBeingPutTogether_AndRemovesWhatWasLeftBehind()
        {
            File.WriteAllText(Path.Combine(_dir, "clip.mp4"), "x");
            var orphan = Folder(Name(), Old);
            var recent = Folder(Name(), DateTime.UtcNow);
            Directory.CreateDirectory(Path.Combine(_dir, "other"));
            var others = Folder(Path.Combine("other", Name()), Old);

            var found = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>();
            var files = UploadStaging.Without(new DirectoryInfo(_dir).EnumerateFiles("*.*", SearchOption.AllDirectories), found).Select(file => file.FullName).ToList();

            Assert.Equal([Path.Combine(_dir, "clip.mp4")], files);
            Assert.Equal(3, found.Count);

            // another user's folder isn't of the library scanned
            UploadStaging.Sweep(found.Keys.Where(root => !root.StartsWith(Path.Combine(_dir, "other"))), UploadStaging.MaxAge(), NullLogger.Instance);

            Assert.False(Directory.Exists(orphan));
            Assert.True(Directory.Exists(recent));
            Assert.True(Directory.Exists(others));
        }

        [Fact]
        public void TheOneAFileIsIn_IsToldByItsPath()
        {
            var name = Name();

            Assert.Equal(Path.Combine(_dir, name), UploadStaging.Root(Path.Combine(_dir, name, "clip.mp4")));
            Assert.Equal(Path.Combine(_dir, name), UploadStaging.Root(Path.Combine(_dir, name)));
            Assert.Null(UploadStaging.Root(Path.Combine(_dir, "clip.mp4")));
        }
    }
}
