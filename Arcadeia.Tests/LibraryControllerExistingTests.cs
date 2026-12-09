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

using Arcadeia.Controllers;
using Xunit;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests which file of the index a newly downloaded one is taken to be a duplicate of.
    /// </summary>
    public class LibraryControllerExistingTests
    {
        private static Models.MediaContainer File(string fullPath, params string[] flags)
        {
            return new Models.MediaContainer { Name = Path.GetFileName(fullPath), FullPath = fullPath, Flags = flags };
        }

        [Fact]
        public void FindExisting_WithNoCandidates_ReturnsNull()
        {
            Assert.Null(LibraryController.FindExisting([], "/library/new.mp4"));
        }

        [Fact]
        public void FindExisting_WithAnotherFileOfTheContent_ReturnsIt()
        {
            var existing = LibraryController.FindExisting([File("/library/old.mp4")], "/library/new.mp4");

            Assert.Equal("/library/old.mp4", existing?.FullPath);
        }

        [Fact]
        public void FindExisting_IgnoresTheNewFileItself()
        {
            Assert.Null(LibraryController.FindExisting([File("/library/new.mp4")], "/library/new.mp4"));
        }

        [Fact]
        public void FindExisting_IgnoresTheDeletedFiles()
        {
            var candidates = new[] { File("/library/deleted.mp4", "Deleted"), File("/library/kept.mp4", "Favorite") };

            Assert.Equal("/library/kept.mp4", LibraryController.FindExisting(candidates, "/library/new.mp4")?.FullPath);
            Assert.Null(LibraryController.FindExisting([File("/library/deleted.mp4", "Favorite", "Deleted")], "/library/new.mp4"));
        }

        [Fact]
        public void FindExisting_IgnoresTheEntriesWithoutAPath()
        {
            Assert.Null(LibraryController.FindExisting([new Models.MediaContainer { Name = "old.mp4" }], "/library/new.mp4"));
        }
    }
}
