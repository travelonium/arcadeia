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
    /// Tests that an update sent by the UI, e.g. for a rename or a flag, leaves what the UI is not
    /// allowed to update as it's stored, most of which the UI isn't even given.
    /// </summary>
    public class LibraryControllerKeepStoredTests
    {
        private static Models.MediaContainer Stored() => new()
        {
            Id = "clip",
            Name = "clip.mp4",
            Description = "Before",
            Size = 4096,
            Checksum = "6ff79c5a47e86e6c",
            Duration = 30.0,
            Width = 1920,
            Height = 1080,
            Views = 7,
            Transcript = "Hello there.",
            TranscriptLanguage = "en",
            TranscriptSegments = "[{\"start\":0,\"end\":1,\"text\":\"Hello there.\"}]",
            Subtitles = "[]",
            Fingerprint = "ef7f1f43c1f1f0f0",
            Sharpness = 84.25,
            Url = "https://example.com/clip",
            Location = "59.3293,18.0686",
            Located = true,
            City = "Stockholm",
            Region = "Stockholm",
            Country = "Sweden",
            Flags = [],
        };

        [Fact]
        public void KeepStored_KeepsTheTranscriptTheUIIsNotGiven()
        {
            // What the UI sends back for a rename: neither the transcript nor its segments.
            var modified = new Models.MediaContainer { Id = "clip", Name = "renamed.mp4", TranscriptLanguage = "en", Subtitles = "[]", Flags = [] };

            LibraryController.KeepStored(modified, Stored());

            Assert.Equal("Hello there.", modified.Transcript);
            Assert.Equal(Stored().TranscriptSegments, modified.TranscriptSegments);
            Assert.Equal("ef7f1f43c1f1f0f0", modified.Fingerprint);
            Assert.Equal(84.25, modified.Sharpness);
            Assert.Equal("https://example.com/clip", modified.Url);
        }

        [Fact]
        public void KeepStored_KeepsTheLocationAndThePlaceTheUIIsNotGiven()
        {
            var modified = new Models.MediaContainer { Id = "clip", Name = "renamed.mp4", Flags = ["Favorite"] };

            LibraryController.KeepStored(modified, Stored());

            Assert.Equal("59.3293,18.0686", modified.Location);
            Assert.True(modified.Located);
            Assert.Equal("Stockholm", modified.City);
            Assert.Equal("Stockholm", modified.Region);
            Assert.Equal("Sweden", modified.Country);
        }

        [Fact]
        public void KeepStored_IgnoresWhatTheUISendsOfIt()
        {
            var modified = new Models.MediaContainer
            {
                Id = "clip",
                Views = 99,
                Transcript = "Something else.",
                TranscriptLanguage = "fr",
                TranscriptSegments = "[]",
                Subtitles = "[{\"Index\":2}]",
                Fingerprint = "0000000000000000",
                Sharpness = 1.0,
                Url = "https://example.com/other",
            };

            LibraryController.KeepStored(modified, Stored());

            Assert.Equal(7, modified.Views);
            Assert.Equal("Hello there.", modified.Transcript);
            Assert.Equal("en", modified.TranscriptLanguage);
            Assert.Equal("[]", modified.Subtitles);
            Assert.Equal("ef7f1f43c1f1f0f0", modified.Fingerprint);
            Assert.Equal(84.25, modified.Sharpness);
            Assert.Equal("https://example.com/clip", modified.Url);
        }

        [Fact]
        public void KeepStored_RestoresTheServerOwnedFieldsReadFromTheFile()
        {
            // The checksum keys the shared thumbnails store and the duration sizes the playlist, so a
            // client must not be able to overwrite either (or the size and dimensions) through a PATCH.
            var modified = new Models.MediaContainer
            {
                Id = "clip",
                Size = 1,
                Checksum = "442a53423288851d",
                Duration = 5_000_000.0,
                Width = 2,
                Height = 3,
            };

            LibraryController.KeepStored(modified, Stored());

            Assert.Equal(4096, modified.Size);
            Assert.Equal("6ff79c5a47e86e6c", modified.Checksum);
            Assert.Equal(30.0, modified.Duration);
            Assert.Equal(1920, modified.Width);
            Assert.Equal(1080, modified.Height);
        }

        [Fact]
        public void KeepStored_LeavesWhatTheUIMayUpdate()
        {
            var modified = new Models.MediaContainer { Id = "clip", Name = "renamed.mp4", Description = "After", Flags = ["Favorite"] };

            LibraryController.KeepStored(modified, Stored());

            Assert.Equal("renamed.mp4", modified.Name);
            Assert.Equal("After", modified.Description);
            Assert.Equal(["Favorite"], modified.Flags!);
        }

        [Fact]
        public void KeepStored_KeepsNothingWhereNothingIsStored()
        {
            var modified = new Models.MediaContainer { Id = "folder", Transcript = "Made up.", Fingerprint = "0000000000000000", Sharpness = 1.0, Url = "https://example.com/made-up" };

            LibraryController.KeepStored(modified, new Models.MediaContainer { Id = "folder" });

            Assert.Null(modified.Transcript);
            Assert.Null(modified.Fingerprint);
            Assert.Null(modified.Sharpness);
            Assert.Null(modified.Url);
        }
    }
}
