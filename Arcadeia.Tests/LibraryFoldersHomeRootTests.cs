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

namespace Arcadeia.Tests
{
    // A homes root set with a trailing separator still names the homes root folder itself, which an
    // admin's library holding it can open; only the homes inside it are kept to their owners.
    public class LibraryFoldersHomeRootTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "arcadeia-homeroot-" + Guid.NewGuid().ToString("N"));

        public LibraryFoldersHomeRootTests()
        {
            Directory.CreateDirectory(Path.Combine(_root, "Homes", "alice"));
            Directory.CreateDirectory(Path.Combine(_root, "Homes", "bob"));
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        [Theory]
        [InlineData("")]
        [InlineData("/")]
        public void TheHomesRootItself_IsInTheLibrary_WhateverItsTrailingSeparator(string trailing)
        {
            var homes = Path.Combine(_root, "Homes");
            var folders = new LibraryFolders("alice-id", Path.Combine(homes, "alice"), homes + trailing, [_root], []);

            Assert.True(folders.Contains(homes));
            Assert.True(folders.Contains(Path.Combine(homes, "alice")));
            Assert.False(folders.Contains(Path.Combine(homes, "bob")));
        }
    }
}
