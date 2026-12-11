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
    /// <summary>
    /// Tests that a location is named after the place nearest to it, of places written the way
    /// GeoNames writes them.
    /// </summary>
    public class MediaPlacesTests
    {
        // A place as a line of the geoname table: geonameid, name, asciiname, alternatenames,
        // latitude, longitude, feature class, feature code, country code, cc2, admin1 code, admin2
        // code, admin3 code, admin4 code, population, elevation, dem, timezone, modification date
        private static string City(int id, string name, double latitude, double longitude, string code, string country, string region)
        {
            return FormattableString.Invariant($"{id}\t{name}\t{name}\t\t{latitude}\t{longitude}\tP\t{code}\t{country}\t\t{region}\t\t\t\t1000\t\t10\tEtc/UTC\t2026-01-01");
        }

        private static readonly string Cities = string.Join("\n",
            City(2673730, "Stockholm", 59.32938, 18.06871, "PPLC", "SE", "26"),
            City(2676209, "Södermalm", 59.31278, 18.07577, "PPLX", "SE", "26"),
            City(2666199, "Uppsala", 59.85882, 17.63889, "PPLA", "SE", "21"),
            City(2147714, "Sydney", -33.86785, 151.20732, "PPLA", "AU", "02"),
            City(3451190, "Rio de Janeiro", -22.90642, -43.18223, "PPLA", "BR", "21"),
            City(2198148, "Suva", -18.14161, 178.44149, "PPLC", "FJ", "01"),
            City(9000001, "Dateline", -17.0, 179.95, "PPL", "FJ", "03"),
            City(2729907, "Longyearbyen", 78.22334, 15.64689, "PPLA", "SJ", "21"),
            City(9000002, "Nowhere", 10.0, 10.0, "PPL", "ZZ", "00"),
            City(9000003, "Ruins", 10.01, 10.01, "PPLH", "ZZ", "00"),
            "not a place at all",
            "9000004\tBroken\tBroken\t\tnorth\teast\tP\tPPL\tSE\t\t26");

        private const string Regions =
            "SE.26\tStockholm\tStockholm\t2673722\n" +
            "SE.21\tUppsala\tUppsala\t2666218\n" +
            "AU.02\tNew South Wales\tNew South Wales\t2155400\n" +
            "BR.21\tRio de Janeiro\tRio de Janeiro\t3451189\n" +
            "FJ.01\tCentral\tCentral\t2205218\n" +
            "FJ.03\tEastern\tEastern\t2204741\n" +
            "SJ.21\tSvalbard\tSvalbard\t607072\n";

        private const string Countries =
            "# The names of the countries\n" +
            "#ISO\tISO3\tISO-Numeric\tfips\tCountry\tCapital\n" +
            "SE\tSWE\t752\tSW\tSweden\tStockholm\n" +
            "AU\tAUS\t036\tAS\tAustralia\tCanberra\n" +
            "BR\tBRA\t076\tBR\tBrazil\tBrasilia\n" +
            "FJ\tFJI\t242\tFJ\tFiji\tSuva\n" +
            "SJ\tSJM\t744\tSV\tSvalbard and Jan Mayen\tLongyearbyen\n";

        private static MediaPlaces Places() => MediaPlaces.Read(new StringReader(Cities), new StringReader(Regions), new StringReader(Countries));

        [Fact]
        public void Read_ReadsThePlacesALocationIsNamedAfter()
        {
            // Neither the section of a city nor the ruins, nor the lines that aren't places
            Assert.Equal(8, Places().Count);
        }

        [Theory]
        [InlineData(59.3275, 18.0546, "Stockholm", "Stockholm", "Sweden")]
        [InlineData(-33.8568, 151.2153, "Sydney", "New South Wales", "Australia")]
        [InlineData(-22.9519, -43.2105, "Rio de Janeiro", "Rio de Janeiro", "Brazil")]
        [InlineData(59.8, 17.6, "Uppsala", "Uppsala", "Sweden")]
        public void Nearest_NamesALocationAfterThePlaceNearestToIt(double latitude, double longitude, string city, string region, string country)
        {
            Assert.Equal(new MediaPlace(city, region, country), Places().Nearest(latitude, longitude));
        }

        [Fact]
        public void Nearest_NamesALocationInASectionOfACityAfterTheCity()
        {
            // Right where Södermalm is, which is a section of Stockholm
            Assert.Equal("Stockholm", Places().Nearest(59.31278, 18.07577)?.City);
        }

        [Fact]
        public void Nearest_OfALocationFartherFromAnyPlace_HasTheRegionAndTheCountryAlone()
        {
            // Some 110 kilometers north of Sydney
            Assert.Equal(new MediaPlace(null, "New South Wales", "Australia"), Places().Nearest(-32.87, 151.2));
        }

        [Theory]
        [InlineData(0.0, -30.0)]
        [InlineData(-33.87, 154.5)]
        [InlineData(90.0, 0.0)]
        [InlineData(-90.0, 0.0)]
        public void Nearest_OfALocationFarFromAllPlaces_IsNothing(double latitude, double longitude)
        {
            Assert.Null(Places().Nearest(latitude, longitude));
        }

        [Fact]
        public void Nearest_FindsAPlaceAcrossTheMeridianTheDateChangesAt()
        {
            // Some 10 kilometers east of it, on the other side
            Assert.Equal(new MediaPlace("Dateline", "Eastern", "Fiji"), Places().Nearest(-17.0, -179.95));

            // Some 130 kilometers from it on the other side, which is too far to be named after
            // it, and nearer than Suva is on the same side
            Assert.Equal(new MediaPlace(null, "Eastern", "Fiji"), Places().Nearest(-18.14161, -179.9));
        }

        [Fact]
        public void Nearest_ReachesOverTheShorterDegreesNearAPole()
        {
            // Some 15 kilometers west of Longyearbyen, which are two thirds of a degree up there
            Assert.Equal("Longyearbyen", Places().Nearest(78.25, 15.0)?.City);

            // Some 150 kilometers west of it, which are more than six degrees
            Assert.Equal(new MediaPlace(null, "Svalbard", "Svalbard and Jan Mayen"), Places().Nearest(78.22334, 9.0));
        }

        [Fact]
        public void Nearest_OfAPlaceOfNoRegionNorCountry_HasItsNameAlone()
        {
            Assert.Equal(new MediaPlace("Nowhere", null, null), Places().Nearest(10.0, 10.0));

            // Farther from it there's nothing left to tell
            Assert.Null(Places().Nearest(11.0, 10.0));
        }

        [Fact]
        public void Nearest_WithoutTheNamesOfTheRegionsAndTheCountries_HasTheCityAlone()
        {
            var places = MediaPlaces.Read(new StringReader(Cities));

            Assert.Equal(new MediaPlace("Stockholm", null, null), places.Nearest(59.3275, 18.0546));
        }

        [Theory]
        [InlineData(double.NaN, 18.0)]
        [InlineData(59.0, double.PositiveInfinity)]
        [InlineData(91.0, 18.0)]
        [InlineData(59.0, -181.0)]
        public void Nearest_OfWhatIsNoLocation_IsNothing(double latitude, double longitude)
        {
            Assert.Null(Places().Nearest(latitude, longitude));
        }

        [Fact]
        public void Distance_IsOverTheSurfaceOfTheEarth()
        {
            Assert.Equal(111.195, MediaPlaces.Distance(0, 0, 1, 0), 3);
            Assert.Equal(111.195, MediaPlaces.Distance(0, 179.5, 0, -179.5), 3);
            Assert.Equal(0, MediaPlaces.Distance(59.3293, 18.0686, 59.3293, 18.0686), 6);
        }

        [Fact]
        public void Load_ReadsThePlacesOfADirectory()
        {
            string directory = Path.Combine(Path.GetTempPath(), "arcadeia-places-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(directory);

            try
            {
                // No places as long as the cities aren't there
                File.WriteAllText(Path.Combine(directory, MediaPlaces.Countries), Countries);
                Assert.Null(MediaPlaces.Load(directory));

                // The names of the regions are missing, which leaves the places without theirs
                File.WriteAllText(Path.Combine(directory, MediaPlaces.Cities), Cities);

                Assert.Equal(new MediaPlace("Stockholm", null, "Sweden"), MediaPlaces.Load(directory)?.Nearest(59.3275, 18.0546));
            }
            finally
            {
                Directory.Delete(directory, true);
            }

            Assert.Null(MediaPlaces.Load(directory));
        }
    }
}
