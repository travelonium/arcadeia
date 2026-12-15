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

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests which folders can be scanned on their own, and which entries of the index are those
    /// of a folder.
    /// </summary>
    public class ScannerServiceFolderTests
    {
        [Theory]
        [InlineData("/library/.0123456789abcdef0123456789abcdef.upload/clip.mp4", true)]
        [InlineData("/library/.0123456789abcdef0123456789abcdef.upload", true)]
        [InlineData("/library/clip.mp4", false)]
        [InlineData("/library/family.upload/clip.mp4", false)]
        public void UploadStaging_IsNeverIndexed(string path, bool staging)
        {
            Assert.Equal(staging, ScannerService.IsUploadStagingPath(path));
        }

        // A path as the platform writes it in full, which is as it is on all but Windows
        private static string Full(string path) => Path.GetFullPath(path);

        private static readonly string[] Folders = ["/Network", "/Uploads/"];

        [Theory]
        [InlineData("/Network", "/Network")]
        [InlineData("/Network/", "/Network")]
        [InlineData("/Network/Photos/2024/", "/Network/Photos/2024")]
        [InlineData("/Network/Photos/2024", "/Network/Photos/2024")]
        [InlineData("/Network/My Photos (2024) [raw]/", "/Network/My Photos (2024) [raw]")]
        [InlineData("/Uploads", "/Uploads")]
        [InlineData("/Uploads/Clips/", "/Uploads/Clips")]
        [InlineData("/Network/Photos/../Videos/", "/Network/Videos")]
        [InlineData("/Network//Photos/", "/Network/Photos")]
        public void Folder_OfOneThatIsScannedOrInOne_IsItsFullPath(string path, string folder)
        {
            Assert.Equal(Full(folder), ScannerService.Folder(path, Folders));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("/")]
        [InlineData("/etc")]
        [InlineData("/Network2")]
        [InlineData("/Network2/Photos/")]
        [InlineData("/NetworkPhotos")]
        [InlineData("/network/Photos/")]
        [InlineData("/Network/../etc/")]
        [InlineData("/Network/Photos/../../etc")]
        [InlineData("/Uploads/../")]
        public void Folder_OfOneThatIsNeither_IsNothing(string? path)
        {
            Assert.Null(ScannerService.Folder(path, Folders));
        }

        [Fact]
        public void Folder_WithNoFoldersToScan_IsNothing()
        {
            Assert.Null(ScannerService.Folder("/Network/Photos/", []));
            Assert.Null(ScannerService.Folder("/Network/Photos/", ["", " "]));
        }

        [Theory]
        [InlineData("/Network/Photos/2024")]
        [InlineData("/Network/Photos/2024/")]
        public void Under_AsksForTheEntriesPastTheSeparatorOfTheFolder(string folder)
        {
            // With the separator, as /Network/Photos/2024-backup is not in /Network/Photos/2024
            Assert.Equal("{!prefix f=fullPath}/Network/Photos/2024" + Path.DirectorySeparatorChar, ScannerService.Under(folder));
        }

        [Fact]
        public void Under_TakesThePathAsItIs()
        {
            Assert.Equal("{!prefix f=fullPath}/Network/My Photos (2024) [raw]: a+b" + Path.DirectorySeparatorChar, ScannerService.Under("/Network/My Photos (2024) [raw]: a+b"));
        }
    }
}
