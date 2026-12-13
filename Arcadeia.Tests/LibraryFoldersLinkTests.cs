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
using Arcadeia;

namespace Arcadeia.Tests
{
    // Containment is decided on where a path really leads, not only on how it's written, so a link
    // inside a library folder can't make an outside file (or another user's home, or a hidden path)
    // count as part of the library. A link that stays inside the library still counts, including
    // when a library folder is itself reached through a link.
    public class LibraryFoldersLinkTests : IDisposable
    {
        private readonly string _root;

        public LibraryFoldersLinkTests()
        {
            _root = Path.Combine(AppContext.BaseDirectory, "folderlinks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        private string At(params string[] parts) => Path.Combine([_root, .. parts]);

        private static void File(string path, string content = "x")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, content);
        }

        [Fact]
        public void ALinkThatStaysInsideTheLibraryIsAllowed()
        {
            File(At("lib", "actual", "clip.mp4"));
            Directory.CreateSymbolicLink(At("lib", "shortcut"), At("lib", "actual"));

            var folders = new LibraryFolders(null, null, null, [At("lib")], []);

            Assert.True(folders.Contains(At("lib", "shortcut", "clip.mp4")));
        }

        [Fact]
        public void ALibraryFolderThatIsItselfALinkIsAllowed()
        {
            File(At("real", "clip.mp4"));
            Directory.CreateSymbolicLink(At("libLink"), At("real"));

            // The folder in the list is the link, as an admin might assign it.
            var folders = new LibraryFolders(null, null, null, [At("libLink")], []);

            Assert.True(folders.Contains(At("libLink", "clip.mp4")));
        }

        [Fact]
        public void ALinkReachingOutOfTheLibraryIsRefused()
        {
            File(At("outside", "secret.mp4"));
            Directory.CreateDirectory(At("lib"));
            Directory.CreateSymbolicLink(At("lib", "evil"), At("outside"));

            var folders = new LibraryFolders(null, null, null, [At("lib")], []);

            Assert.False(folders.Contains(At("lib", "evil", "secret.mp4")));
        }

        [Fact]
        public void ALinkIntoAHiddenPathIsRefused()
        {
            File(At("lib", "secret", "s.mp4"));
            Directory.CreateSymbolicLink(At("lib", "peek"), At("lib", "secret"));

            // 'peek' is not lexically inside the hidden 'secret', so only the resolved test catches it.
            var folders = new LibraryFolders(null, null, null, [At("lib")], []) { Hidden = [At("lib", "secret")] };

            Assert.False(folders.Contains(At("lib", "peek", "s.mp4")));
        }

        [Fact]
        public void ALinkFromOneHomeIntoAnotherIsNotInTheLibraryNorTheHome()
        {
            File(At("homes", "bob", "b.mp4"));
            Directory.CreateDirectory(At("homes", "alice"));
            Directory.CreateSymbolicLink(At("homes", "alice", "peer"), At("homes", "bob"));

            var folders = new LibraryFolders(null, At("homes", "alice"), At("homes"), [At("homes")], []);
            var through = At("homes", "alice", "peer", "b.mp4");

            Assert.False(folders.Contains(through));
            Assert.False(folders.IsHome(through));
        }

        [Fact]
        public void APlainFileInTheHomeIsStillTheHome()
        {
            File(At("homes", "alice", "a.mp4"));

            var folders = new LibraryFolders(null, At("homes", "alice"), At("homes"), [At("homes")], []);

            Assert.True(folders.Contains(At("homes", "alice", "a.mp4")));
            Assert.True(folders.IsHome(At("homes", "alice", "a.mp4")));
        }
    }
}
