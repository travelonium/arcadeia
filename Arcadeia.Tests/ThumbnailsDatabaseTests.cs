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
using Moq;
using Arcadeia.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    public class ThumbnailsDatabaseTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "arcadeia-thumbnails-" + Guid.NewGuid().ToString("N"));

        private ThumbnailsDatabase CreateDatabase()
        {
            // Bypass the required members as only the thumbnails settings are relevant here.
            var settings = Activator.CreateInstance<Settings>();
            settings.Thumbnails = new ThumbnailsSettings
            {
                Database = new ThumbnailsDatabaseSettings { Name = "Thumbnails.sqlite", Path = _directory },
                Video = new() { ["t"] = new ThumbnailSettings { Count = 3 }, ["sprite"] = new ThumbnailSettings { Count = 3, Sprite = true } },
                Photo = new() { ["large"] = new ThumbnailSettings() },
                Audio = [],
            };

            return new ThumbnailsDatabase(Mock.Of<IOptionsMonitor<Settings>>(m => m.CurrentValue == settings), NullLogger<ThumbnailsDatabase>.Instance);
        }

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }

        private static byte[] Bytes(params byte[] bytes) => bytes;

        [Fact]
        public void SetThumbnail_CreatesTheRow_AndKeepsWhatItHas()
        {
            var database = CreateDatabase();
            var first = Bytes(1, 2, 3);
            var second = Bytes(4, 5);

            database.SetThumbnail("a", 0, ref first);
            database.SetThumbnail("a", "large", ref second);

            Assert.True(database.Exists("a"));
            Assert.Equal(first, database.GetThumbnail("a", 0));
            Assert.Equal(second, database.GetThumbnail("a", "large"));
            Assert.Single(database.GetIds());
        }

        [Fact]
        public void SetThumbnail_RefusesAColumnThatIsNotAThumbnail()
        {
            var database = CreateDatabase();
            var data = Bytes(1);

            Assert.Throws<ArgumentException>(() => database.SetThumbnail("a", "id", ref data));
            Assert.Throws<ArgumentException>(() => database.SetThumbnail("a", "x = 1 --", ref data));
        }

        [Fact]
        public void Create_IsDoneOnce()
        {
            var database = CreateDatabase();
            var data = Bytes(7);

            database.SetThumbnail("a", 1, ref data);
            database.Create("a");
            database.Create("a");

            Assert.Single(database.GetIds());
            Assert.Equal(data, database.GetThumbnail("a", 1));
        }

        [Fact]
        public void Share_CopiesTheThumbnails_AndLeavesThoseItCopiesFrom()
        {
            var database = CreateDatabase();
            var first = Bytes(1, 2, 3);
            var sprite = Bytes(9, 9);

            database.SetThumbnail("old", 0, ref first);
            database.SetThumbnail("old", "sprite", ref sprite);

            Assert.True(database.Share("old", "new"));

            Assert.Equal(first, database.GetThumbnail("old", 0));
            Assert.Equal(sprite, database.GetThumbnail("old", "sprite"));
            Assert.Equal(first, database.GetThumbnail("new", 0));
            Assert.Equal(sprite, database.GetThumbnail("new", "sprite"));
            Assert.Equal(2, database.GetIds().Count);
        }

        [Fact]
        public void Share_FillsInOnlyWhatIsMissing_OfARowThatIsThere()
        {
            var database = CreateDatabase();
            var mine = Bytes(1);
            var theirs = Bytes(2);
            var extra = Bytes(3);

            database.SetThumbnail("new", 0, ref theirs);
            database.SetThumbnail("old", 0, ref mine);
            database.SetThumbnail("old", 1, ref extra);

            Assert.True(database.Share("old", "new"));

            Assert.Equal(theirs, database.GetThumbnail("new", 0));
            Assert.Equal(extra, database.GetThumbnail("new", 1));
        }

        [Fact]
        public void Share_OfARowThatIsNotThere_DoesNothing()
        {
            var database = CreateDatabase();

            Assert.False(database.Share("missing", "new"));
            Assert.False(database.Exists("new"));
        }

        [Fact]
        public void AnIdIsNeverPartOfTheStatement()
        {
            var database = CreateDatabase();
            var data = Bytes(1);
            var hostile = "x' OR '1'='1";

            database.SetThumbnail("a", 0, ref data);

            Assert.Empty(database.GetThumbnail(hostile, 0));
            Assert.Equal(0, database.DeleteThumbnails(hostile));
            Assert.True(database.Exists("a"));
        }

        [Fact]
        public void KeyOfThumbnails_IsOfWhatTheFileHolds()
        {
            Assert.Equal("abc-12", MediaFile.KeyOfThumbnails("abc", 12));
            Assert.Null(MediaFile.KeyOfThumbnails(null, 12));
            Assert.Null(MediaFile.KeyOfThumbnails("", 12));
        }
    }
}
