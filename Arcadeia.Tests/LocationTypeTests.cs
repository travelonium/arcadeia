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

using System.Globalization;
using Xunit;
using Arcadeia;

namespace Arcadeia.Tests
{
    public class LocationTypeTests
    {
        // ── Constructors ──────────────────────────────────────────────────────────

        [Fact]
        public void DefaultConstructor_InitializesWithNullValues()
        {
            var l = new LocationType();
            Assert.Null(l.Latitude);
            Assert.Null(l.Longitude);
            Assert.False(l.Valid);
        }

        [Fact]
        public void LatitudeLongitudeConstructor_SetsCorrectValues()
        {
            var l = new LocationType(-33.8568, 151.2153);
            Assert.Equal(-33.8568, l.Latitude);
            Assert.Equal(151.2153, l.Longitude);
            Assert.True(l.Valid);
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData(59.3293, null)]
        [InlineData(null, 18.0686)]
        [InlineData(91.0, 18.0686)]
        [InlineData(59.3293, -181.0)]
        [InlineData(double.NaN, 18.0686)]
        [InlineData(59.3293, double.PositiveInfinity)]
        public void LatitudeLongitudeConstructor_WithoutBothOnTheEarth_HasNeither(double? latitude, double? longitude)
        {
            var l = new LocationType(latitude, longitude);
            Assert.Null(l.Latitude);
            Assert.Null(l.Longitude);
            Assert.False(l.Valid);
        }

        [Fact]
        public void Properties_CanBeSetAndRetrieved()
        {
            var l = new LocationType { Latitude = 59.3293, Longitude = 18.0686 };
            Assert.Equal(59.3293, l.Latitude);
            Assert.Equal(18.0686, l.Longitude);
            Assert.True(l.Valid);

            // One alone, or one that isn't on the earth, is no location
            Assert.False(new LocationType { Latitude = 59.3293 }.Valid);
            Assert.False(new LocationType { Latitude = 95, Longitude = 18.0686 }.Valid);
        }

        [Theory]
        [InlineData("59.3293,18.0686", 59.3293, 18.0686)]
        [InlineData("-33.8568,151.2153", -33.8568, 151.2153)]
        [InlineData("-22.9519,-43.2105", -22.9519, -43.2105)]
        [InlineData("0,0", 0.0, 0.0)]
        [InlineData("90,-180", 90.0, -180.0)]
        public void StringConstructor_WithValidFormat_ParsesCorrectly(string location, double expectedLatitude, double expectedLongitude)
        {
            var l = new LocationType(location);
            Assert.Equal(expectedLatitude, l.Latitude);
            Assert.Equal(expectedLongitude, l.Longitude);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("somewhere")]
        [InlineData("59.3293")]
        [InlineData("59.3293,18.0686,12")]
        [InlineData("95,18")]
        [InlineData("59,190")]
        [InlineData("59.3293,east")]
        public void StringConstructor_WithInvalidFormat_HasNeither(string? location)
        {
            var l = new LocationType(location);
            Assert.Null(l.Latitude);
            Assert.Null(l.Longitude);
            Assert.False(l.Valid);
        }

        // ── ToString ──────────────────────────────────────────────────────────────

        [Theory]
        [InlineData(59.3293, 18.0686, "59.3293,18.0686")]
        [InlineData(-33.8568, 151.2153, "-33.8568,151.2153")]
        [InlineData(-22.95190000004, -43.2105, "-22.9519,-43.2105")]
        [InlineData(0.0, 0.0, "0,0")]
        public void ToString_WithValidLocation_ReturnsLatitudeAndLongitude(double latitude, double longitude, string expected)
        {
            Assert.Equal(expected, new LocationType(latitude, longitude).ToString());
        }

        [Fact]
        public void ToString_WithNoLocation_ReturnsEmptyString()
        {
            Assert.Equal("", new LocationType().ToString());
            Assert.Equal("", new LocationType { Latitude = 59.3293 }.ToString());
        }

        [Fact]
        public void ToString_RoundTripsThroughTheStringConstructor()
        {
            var l = new LocationType(-33.8568, 151.2153);
            Assert.Equal(l, new LocationType(l.ToString()));
        }

        [Fact]
        public void ToStringAndStringConstructor_AreTheSameWhateverTheLanguageOfTheServer()
        {
            var culture = Thread.CurrentThread.CurrentCulture;

            try
            {
                // A comma is the decimal separator of Swedish
                Thread.CurrentThread.CurrentCulture = new CultureInfo("sv-SE");

                Assert.Equal("59.3293,18.0686", new LocationType(59.3293, 18.0686).ToString());
                Assert.Equal(new LocationType(59.3293, 18.0686), new LocationType("59.3293,18.0686"));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = culture;
            }
        }

        // ── Equality ──────────────────────────────────────────────────────────────

        [Fact]
        public void Equals_WithSameValues_ReturnsTrue()
        {
            var l1 = new LocationType(59.3293, 18.0686);
            var l2 = new LocationType(59.3293, 18.0686);
            Assert.True(l1.Equals(l2));
            Assert.True(l1 == l2);
            Assert.False(l1 != l2);
            Assert.Equal(l1.GetHashCode(), l2.GetHashCode());
        }

        [Fact]
        public void Equals_WithDifferentValues_ReturnsFalse()
        {
            var l1 = new LocationType(59.3293, 18.0686);
            var l2 = new LocationType(-33.8568, 151.2153);
            Assert.False(l1.Equals(l2));
            Assert.False(l1 == l2);
            Assert.True(l1 != l2);
        }

        [Fact]
        public void Equals_WithNoLocationOnEitherSide_ReturnsTrue()
        {
            Assert.True(new LocationType() == new LocationType(null));
            Assert.False(new LocationType() == new LocationType(59.3293, 18.0686));
        }

        [Fact]
        public void Equals_WithNull_ReturnsFalse()
        {
            var l = new LocationType(59.3293, 18.0686);
            Assert.False(l.Equals(null));
            Assert.False(l == null);
            Assert.True((LocationType?)null == null);
            Assert.False(l.Equals((object)"59.3293,18.0686"));
        }
    }
}
