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
    // LibraryPaths.ResolveLinks must say where a path really leads once every symbolic link along it
    // is followed, so a link inside a library folder can't make an outside file count as part of the
    // library. These exercise the primitive on real links before it gates anything.
    public class ResolveLinksTests : IDisposable
    {
        private readonly string _root;

        public ResolveLinksTests()
        {
            // A writable, executable place in the sandbox (the temp dir may be noexec); unique per test.
            _root = Path.Combine(AppContext.BaseDirectory, "resolvelinks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        private string Path2(params string[] parts) => Path.Combine([_root, .. parts]);
        private static string Norm(string p) => LibraryPaths.Normalize(p)!;

        [Fact]
        public void ARealFileResolvesToItself()
        {
            Directory.CreateDirectory(Path2("dir"));
            File.WriteAllText(Path2("dir", "f.txt"), "x");

            Assert.Equal(Norm(Path2("dir", "f.txt")), LibraryPaths.ResolveLinks(Path2("dir", "f.txt")));
        }

        [Fact]
        public void AMidPathDirectoryLinkIsFollowed()
        {
            Directory.CreateDirectory(Path2("real"));
            File.WriteAllText(Path2("real", "f.txt"), "x");
            Directory.CreateSymbolicLink(Path2("link"), Path2("real"));

            // link/f.txt really lives at real/f.txt
            Assert.Equal(Norm(Path2("real", "f.txt")), LibraryPaths.ResolveLinks(Path2("link", "f.txt")));
        }

        [Fact]
        public void ARelativeLinkIsResolvedAgainstItsOwnFolder()
        {
            Directory.CreateDirectory(Path2("a"));
            Directory.CreateDirectory(Path2("b"));
            File.WriteAllText(Path2("b", "f.txt"), "x");
            Directory.CreateSymbolicLink(Path2("a", "peer"), Path.Combine("..", "b"));

            Assert.Equal(Norm(Path2("b", "f.txt")), LibraryPaths.ResolveLinks(Path2("a", "peer", "f.txt")));
        }

        [Fact]
        public void ALinkToALinkIsFollowedThrough()
        {
            File.WriteAllText(Path2("real.txt"), "x");
            File.CreateSymbolicLink(Path2("one.txt"), Path2("real.txt"));
            File.CreateSymbolicLink(Path2("two.txt"), Path2("one.txt"));

            Assert.Equal(Norm(Path2("real.txt")), LibraryPaths.ResolveLinks(Path2("two.txt")));
        }

        [Fact]
        public void ATargetReachedThroughAnotherLinkIsFullyResolved()
        {
            Directory.CreateDirectory(Path2("real"));
            File.WriteAllText(Path2("real", "f.txt"), "x");
            Directory.CreateSymbolicLink(Path2("mid"), Path2("real"));
            // outer -> mid (which is itself a link to real)
            Directory.CreateSymbolicLink(Path2("outer"), Path2("mid"));

            Assert.Equal(Norm(Path2("real", "f.txt")), LibraryPaths.ResolveLinks(Path2("outer", "f.txt")));
        }

        [Fact]
        public void ADanglingLeafLinkResolvesToItsMissingTarget()
        {
            // Detected as a link (lstat-style) even though the target is absent, so it resolves to
            // the target path rather than being mistaken for an ordinary not-yet-existing file.
            File.CreateSymbolicLink(Path2("dangling.txt"), Path2("gone.txt"));

            Assert.Equal(Norm(Path2("gone.txt")), LibraryPaths.ResolveLinks(Path2("dangling.txt")));
        }

        [Fact]
        public void ANonexistentTailIsKeptAsWritten()
        {
            Directory.CreateDirectory(Path2("dir"));

            // Nothing exists at dir/new/sub; it's kept lexically (an upload or new-folder target).
            Assert.Equal(Norm(Path2("dir", "new", "sub")), LibraryPaths.ResolveLinks(Path2("dir", "new", "sub")));
        }

        [Fact]
        public void ALoopFailsClosed()
        {
            Directory.CreateSymbolicLink(Path2("x"), Path2("y"));
            Directory.CreateSymbolicLink(Path2("y"), Path2("x"));

            Assert.Null(LibraryPaths.ResolveLinks(Path2("x", "f.txt")));
        }
    }
}
