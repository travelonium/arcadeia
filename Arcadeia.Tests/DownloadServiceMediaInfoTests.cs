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
    /// Tests what's read of a URL from what yt-dlp prints of it before it's downloaded.
    /// </summary>
    public class DownloadServiceMediaInfoTests
    {
        [Fact]
        public void ParseMediaInfo_ReadsTheAddressOfThePageAndTheNameOfTheFile()
        {
            var info = DownloadService.ParseMediaInfo("https://www.youtube.com/watch?v=jNQXAC9IVRw\nMe at the zoo.webm\n");

            Assert.Equal("https://www.youtube.com/watch?v=jNQXAC9IVRw", info.WebpageUrl);
            Assert.Equal("Me at the zoo.webm", info.FileName);
        }

        [Fact]
        public void ParseMediaInfo_IgnoresTheEndsOfTheLines()
        {
            var info = DownloadService.ParseMediaInfo("https://example.com/a\r\n  A video.mp4  \r\n");

            Assert.Equal("https://example.com/a", info.WebpageUrl);
            Assert.Equal("A video.mp4", info.FileName);
        }

        [Fact]
        public void ParseMediaInfo_OfSeveralFiles_HasNeither()
        {
            var info = DownloadService.ParseMediaInfo("https://example.com/1\nOne.mp4\nhttps://example.com/2\nTwo.mp4\n");

            Assert.Null(info.WebpageUrl);
            Assert.Null(info.FileName);
        }

        [Fact]
        public void ParseMediaInfo_OfNothing_HasNeither()
        {
            var info = DownloadService.ParseMediaInfo("");

            Assert.Null(info.WebpageUrl);
            Assert.Null(info.FileName);
        }
    }
}
