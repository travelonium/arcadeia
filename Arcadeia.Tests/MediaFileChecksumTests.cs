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

using System.Text;
using Xunit;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Pins the checksum of known content. The UI calculates the checksum of a file before uploading
    /// it and looks it up in the index, so the same content is tested to yield the same checksums in
    /// UI/src/checksum.test.js. Changing one side without the other stops the lookup from matching.
    /// </summary>
    public class MediaFileChecksumUnitTests
    {
        private static string Checksum(byte[] content)
        {
            return MediaFile.CalculateChecksum(new MemoryStream(content));
        }

        [Fact]
        public void CalculateChecksum_OfNothing()
        {
            Assert.Equal("2d06800538d394c2", Checksum([]));
        }

        [Fact]
        public void CalculateChecksum_OfText()
        {
            Assert.Equal("0e92c6a29bda5f97", Checksum(Encoding.UTF8.GetBytes("Arcadeia checksum contract")));
        }

        [Fact]
        public void CalculateChecksum_OfContentLargerThanTheBuffer()
        {
            var content = new byte[3 * 1024 * 1024 + 17];

            for (int i = 0; i < content.Length; i++) content[i] = (byte)((i * 31 + 7) & 255);

            Assert.Equal("d60b25da5ed5af00", Checksum(content));
        }
    }
}
