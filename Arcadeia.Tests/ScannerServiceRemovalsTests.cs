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
using Xunit;

using Entry = Arcadeia.Services.ScannerService.Entry;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests what a scan removes of the index once it's gone through a folder, and when it holds
    /// that back for there being too much of it gone to be sure of.
    /// </summary>
    public class ScannerServiceRemovalsTests
    {
        private static readonly DateTime Then = new(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc);

        private static Entry Photo(string path, int day = 0, string? id = null) => new(id ?? path, "Photo", path, Then.AddDays(day));

        private static Entry Video(string path, int day = 0, string? id = null) => new(id ?? path, "Video", path, Then.AddDays(day));

        private static Entry Folder(string path, int day = 0, string? id = null) => new(id ?? path, "Folder", path, Then.AddDays(day));

        // The entries of so many photos of a folder, of which the first ones are gone
        private static (List<Entry> Entries, Func<Entry, bool> Exists) Photos(int total, int gone)
        {
            var entries = Enumerable.Range(0, total).Select(index => Photo($"/Network/Photos/{index:D4}.jpg")).ToList();
            var missing = entries.Take(gone).Select(entry => entry.FullPath).ToHashSet();

            return (entries, entry => !missing.Contains(entry.FullPath));
        }

        [Fact]
        public void Missing_OfFilesAndFoldersThatAreGone_IsThoseAlone()
        {
            Entry[] entries =
            [
                Folder("/Network/Photos/"),
                Photo("/Network/Photos/here.jpg"),
                Photo("/Network/Photos/gone.jpg"),
                Video("/Network/Photos/gone.mp4"),
                Folder("/Network/Photos/Kept/"),
                Folder("/Network/Photos/Gone/"),
            ];

            var removals = ScannerService.Missing(entries, entry => !entry.FullPath.Contains("gone", StringComparison.OrdinalIgnoreCase), 1, false);

            Assert.Equal(["/Network/Photos/gone.jpg", "/Network/Photos/gone.mp4"], removals.Files.Select(entry => entry.FullPath));
            Assert.Equal(["/Network/Photos/Gone/"], removals.Folders.Select(entry => entry.FullPath));
            Assert.Empty(removals.Duplicates);
            Assert.Equal(0, removals.Held);
            Assert.Equal(3, removals.Count);
        }

        [Fact]
        public void Missing_OfNothingGone_IsNothing()
        {
            Entry[] entries = [Folder("/Network/Photos/"), Photo("/Network/Photos/here.jpg")];

            var removals = ScannerService.Missing(entries, _ => true, 1, false);

            Assert.Empty(removals.Files);
            Assert.Empty(removals.Folders);
            Assert.Equal(0, removals.Held);
            Assert.Equal(0, removals.Count);
        }

        [Fact]
        public void Missing_OfFoldersInFolders_IsTheDeepestFirst()
        {
            Entry[] entries =
            [
                Folder("/Network/Gone/"),
                Folder("/Network/Gone/2024/Summer/"),
                Folder("/Network/Gone/2024/"),
                Folder("/Network/Gone/2023/"),
            ];

            var removals = ScannerService.Missing(entries, _ => false, 1, false);

            var folders = removals.Folders.Select(entry => entry.FullPath).ToList();

            Assert.Equal(4, folders.Count);

            // Each is after all there is in it
            foreach (var folder in folders)
            {
                Assert.All(folders.Where(other => (other != folder) && other.StartsWith(folder)), other => Assert.True(folders.IndexOf(other) < folders.IndexOf(folder)));
            }

            Assert.Equal("/Network/Gone/", folders[^1]);
        }

        [Theory]
        [InlineData("Drive")]
        [InlineData("Server")]
        [InlineData("Library")]
        [InlineData("Audio")]
        [InlineData("Unknown")]
        [InlineData("")]
        public void Missing_OfWhatIsNeitherAFileNorAFolder_IsNeverIt(string type)
        {
            Entry[] entries = [new("1", type, "/Network/Photos/thing", Then)];

            var removals = ScannerService.Missing(entries, _ => false, 1, true);

            Assert.Equal(0, removals.Count);
            Assert.Empty(removals.Duplicates);
        }

        [Fact]
        public void Missing_OfEntriesWithoutAnIdOrAPath_IsNeverThem()
        {
            Entry[] entries = [new("", "Photo", "/Network/Photos/a.jpg", Then), new("1", "Photo", "", Then)];

            var removals = ScannerService.Missing(entries, _ => false, 1, true);

            Assert.Equal(0, removals.Count);
            Assert.Empty(removals.Duplicates);
        }

        [Fact]
        public void Missing_OfAPathIndexedMoreThanOnce_KeepsTheOldest()
        {
            Entry[] entries =
            [
                Photo("/Network/Photos/a.jpg", day: 2, id: "newer"),
                Photo("/Network/Photos/a.jpg", day: 0, id: "oldest"),
                Photo("/Network/Photos/a.jpg", day: 5, id: "newest"),
                Photo("/Network/Photos/b.jpg", id: "other"),
            ];

            var asked = new List<string>();

            var removals = ScannerService.Missing(entries, entry => { asked.Add(entry.Id); return true; }, 2, false);

            Assert.Equal(["newer", "newest"], removals.Duplicates.Select(entry => entry.Id));
            Assert.Equal(0, removals.Count);

            // Only the ones that are kept are looked for
            Assert.Equal(["oldest", "other"], asked);
        }

        [Fact]
        public void Missing_OfAGonePathIndexedMoreThanOnce_IsTheOldestWithTheRestAsDuplicates()
        {
            Entry[] entries =
            [
                Photo("/Network/Photos/a.jpg", day: 1, id: "newer"),
                Photo("/Network/Photos/a.jpg", day: 0, id: "oldest"),
                Photo("/Network/Photos/b.jpg", id: "other"),
            ];

            var removals = ScannerService.Missing(entries, entry => entry.Id == "other", 1, false);

            Assert.Equal(["newer"], removals.Duplicates.Select(entry => entry.Id));
            Assert.Equal(["oldest"], removals.Files.Select(entry => entry.Id));
        }

        [Fact]
        public void Missing_OfAPathThatDiffersByItsLetters_IsNoDuplicate()
        {
            Entry[] entries = [Photo("/Network/Photos/a.jpg"), Photo("/Network/Photos/A.jpg")];

            var removals = ScannerService.Missing(entries, _ => true, 2, false);

            Assert.Empty(removals.Duplicates);
        }

        [Fact]
        public void Missing_OfAFolderFoundWithNoFilesAtAll_IsHeld()
        {
            Entry[] entries = [Folder("/Network/Photos/"), Photo("/Network/Photos/a.jpg"), Photo("/Network/Photos/b.jpg")];

            var removals = ScannerService.Missing(entries, entry => entry.Type == "Folder", 0, false);

            // They're told as held, and none of them as one to remove
            Assert.Equal(2, removals.Held);
            Assert.Equal(0, removals.Count);
            Assert.Empty(removals.Files);
        }

        [Fact]
        public void Missing_OfAFolderFoundWithNoFilesAtAll_IsNotHeldWhenAskedForByHand()
        {
            Entry[] entries = [Folder("/Network/Photos/"), Photo("/Network/Photos/a.jpg"), Photo("/Network/Photos/b.jpg")];

            var removals = ScannerService.Missing(entries, entry => entry.Type == "Folder", 0, true);

            Assert.Equal(0, removals.Held);
            Assert.Equal(2, removals.Count);
        }

        [Fact]
        public void Missing_OfAnEmptyFolderWithNothingGone_IsNotHeld()
        {
            Entry[] entries = [Folder("/Network/Photos/")];

            var removals = ScannerService.Missing(entries, _ => true, 0, false);

            Assert.Equal(0, removals.Held);
        }

        [Theory]
        // Few enough to be believed, however much of the folder they are
        [InlineData(3, 2, false)]
        [InlineData(99, 99, false)]
        [InlineData(120, 99, false)]
        // A great many, which are most of the folder
        [InlineData(100, 100, true)]
        [InlineData(150, 100, true)]
        [InlineData(199, 100, true)]
        [InlineData(5000, 2501, true)]
        // A great many, which are half of the folder or less
        [InlineData(200, 100, false)]
        [InlineData(5000, 2500, false)]
        [InlineData(100000, 300, false)]
        public void Missing_OfMostOfAGreatManyEntries_IsHeld(int total, int gone, bool held)
        {
            var (entries, exists) = Photos(total, gone);

            // Some of its files were found, so it's not a folder with nothing in it
            var removals = ScannerService.Missing(entries, exists, total - gone + 1, false);

            Assert.Equal(held ? gone : 0, removals.Held);
            Assert.Equal(held ? 0 : gone, removals.Files.Count);
            Assert.Equal(held ? 0 : gone, removals.Count);
        }

        [Theory]
        [InlineData(100, 100)]
        [InlineData(5000, 2501)]
        public void Missing_OfMostOfAGreatManyEntries_IsNotHeldWhenAskedForByHand(int total, int gone)
        {
            var (entries, exists) = Photos(total, gone);

            var removals = ScannerService.Missing(entries, exists, total - gone + 1, true);

            Assert.Equal(0, removals.Held);
            Assert.Equal(gone, removals.Count);
        }

        [Fact]
        public void Missing_ThatIsHeld_StillTellsTheDuplicates()
        {
            Entry[] entries =
            [
                Photo("/Network/Photos/a.jpg", day: 0, id: "oldest"),
                Photo("/Network/Photos/a.jpg", day: 1, id: "newer"),
            ];

            var removals = ScannerService.Missing(entries, _ => false, 0, false);

            Assert.Equal(1, removals.Held);
            Assert.Equal(["newer"], removals.Duplicates.Select(entry => entry.Id));
        }

        [Fact]
        public void Missing_CountsTheDuplicatesOfAPathAsOneOfTheFolder()
        {
            // 100 gone paths, each indexed twice, beside 100 that are there: half, which is not most
            var gone = Enumerable.Range(0, 100).SelectMany(index => new[] { Photo($"/Network/Gone/{index}.jpg", 0, $"a{index}"), Photo($"/Network/Gone/{index}.jpg", 1, $"b{index}") });
            var there = Enumerable.Range(0, 100).Select(index => Photo($"/Network/Here/{index}.jpg"));

            var removals = ScannerService.Missing([.. gone, .. there], entry => entry.FullPath.StartsWith("/Network/Here/"), 100, false);

            Assert.Equal(0, removals.Held);
            Assert.Equal(100, removals.Files.Count);
            Assert.Equal(100, removals.Duplicates.Count);
        }

        // A share that lists nothing, of which one album was asked to be scanned and is gone
        private static readonly Entry[] Share =
        [
            Folder("/Network/"),
            Folder("/Network/Gone/"),
            Photo("/Network/Gone/a.jpg"),
            Folder("/Network/Gone/Deeper/"),
            Video("/Network/Gone/Deeper/b.mp4"),
            Folder("/Network/Gone2/"),
            Photo("/Network/Gone2/c.jpg"),
            Folder("/Network/Other/"),
            Photo("/Network/Other/d.jpg"),
        ];

        [Fact]
        public void Missing_OfTheFolderAboveOneThatWasAskedFor_HoldsNoneOfThatOneAlone()
        {
            // Nothing is found but the folder that's scanned
            var removals = ScannerService.Missing(Share, entry => entry.FullPath == "/Network/", 0, true, "/Network/Gone/");

            Assert.Equal(["/Network/Gone/a.jpg", "/Network/Gone/Deeper/b.mp4"], removals.Files.Select(entry => entry.FullPath));
            Assert.Equal(["/Network/Gone/Deeper/", "/Network/Gone/"], removals.Folders.Select(entry => entry.FullPath));

            // The rest is held as it is of a scan that wasn't asked for, one that's named alike included
            Assert.Equal(4, removals.Held);
        }

        [Fact]
        public void Missing_OfTheFolderAboveOneThatWasAskedFor_RemovesTheRestWhenItIsToBeBelieved()
        {
            // Some files are found, and the few others that are gone are no more to be doubted than an automatic scan's
            var removals = ScannerService.Missing(Share, entry => !entry.FullPath.Contains("Gone"), 1, true, "/Network/Gone/");

            Assert.Equal(0, removals.Held);
            Assert.Equal(["/Network/Gone/a.jpg", "/Network/Gone/Deeper/b.mp4", "/Network/Gone2/c.jpg"], removals.Files.Select(entry => entry.FullPath));
            Assert.Equal(["/Network/Gone/Deeper/", "/Network/Gone2/", "/Network/Gone/"], removals.Folders.Select(entry => entry.FullPath));
        }

        [Fact]
        public void Missing_OfAScanThatWasNotAskedFor_HoldsWhateverFolderIsNamed()
        {
            var removals = ScannerService.Missing(Share, entry => entry.FullPath == "/Network/", 0, false, "/Network/Gone/");

            Assert.Equal(8, removals.Held);
            Assert.Equal(0, removals.Count);
        }

        private static readonly string[] Folders = ["/Network", "/Uploads/"];

        private static string Full(string path) => Path.GetFullPath(path);

        [Fact]
        public void Existing_OfAFolderThatIsThere_IsItself()
        {
            Assert.Equal("/Network/Photos/2024", ScannerService.Existing("/Network/Photos/2024", Folders, _ => true));
        }

        [Fact]
        public void Existing_OfAFolderThatIsGone_IsTheNearestOneAboveItThatIsThere()
        {
            string[] there = [Full("/Network"), Full("/Network/Photos")];

            Assert.Equal(Full("/Network/Photos"), ScannerService.Existing(Full("/Network/Photos/2024/Summer"), Folders, there.Contains));
            Assert.Equal(Full("/Network"), ScannerService.Existing(Full("/Network/Gone"), Folders, there.Contains));
        }

        [Fact]
        public void Existing_OfAFolderWithNoneThereThatIsScanned_IsNothing()
        {
            // The one above the folders that are scanned is there, but it's not one to scan
            Assert.Null(ScannerService.Existing(Full("/Network/Photos"), Folders, path => path == Full("/")));
            Assert.Null(ScannerService.Existing(Full("/Uploads"), Folders, _ => false));
            Assert.Null(ScannerService.Existing(null, Folders, _ => true));
        }
    }
}
