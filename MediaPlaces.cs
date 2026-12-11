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

namespace Arcadeia
{
   /// <summary>
   /// Where a photo or a video was taken, by its names: the city, the region the city is in and
   /// the country, of which any may be missing.
   /// </summary>
   public sealed record MediaPlace(string? City, string? Region, string? Country);

   /// <summary>
   /// The places of the world a location is named after, which are the cities, the towns and the
   /// villages of GeoNames, see https://www.geonames.org. A location is named after the place
   /// nearest to it, without anything being asked of anyone: the places are read of the files of
   /// GeoNames once and looked up in memory. As a place is a point rather than the land it covers,
   /// the nearest one isn't always the one a location is in, which shows near the borders.
   /// </summary>
   public sealed class MediaPlaces
   {
      /// <summary>
      /// The cities, the towns and the villages of more than 500 people, a line each.
      /// </summary>
      public const string Cities = "cities500.txt";

      /// <summary>
      /// The names of the regions of the countries, by the codes the cities have them by.
      /// </summary>
      public const string Regions = "admin1CodesASCII.txt";

      /// <summary>
      /// The names of the countries, by the two letters the cities have them by.
      /// </summary>
      public const string Countries = "countryInfo.txt";

      /// <summary>
      /// How far from a place, in kilometers, a location is still named after it.
      /// </summary>
      public const double Near = 50;

      /// <summary>
      /// How far from a place, in kilometers, a location is still taken to be in its region and
      /// its country, as out in a desert or up in the mountains, though no longer named after it.
      /// </summary>
      public const double Far = 200;

      // The parts of a place nobody is in or that are no more, which a location isn't named after:
      // a section of a city, as a location is named after the city instead, and the abandoned,
      // the destroyed and the historical ones.
      private static readonly HashSet<string> Left = ["PPLX", "PPLH", "PPLQ", "PPLW", "PPLCH"];

      // The radius of the earth, in kilometers, and the length of a degree of latitude on it
      private const double Radius = 6371.0088;
      private const double Degree = Radius * Math.PI / 180;

      private readonly record struct Entry(float Latitude, float Longitude, string Name, string? Region, string? Country);

      // The places by the square of a degree a side they're in, a row of 360 for each latitude
      private readonly List<Entry>?[] cells = new List<Entry>?[180 * 360];

      /// <summary>
      /// The number of places there are.
      /// </summary>
      public int Count { get; private set; }

      private MediaPlaces() { }

      /// <summary>
      /// Reads the places of the files of GeoNames in a directory, of which the names of the
      /// regions and of the countries may be missing, in which case the places have none.
      /// </summary>
      /// <returns>The places, or nothing when the directory has none.</returns>
      public static MediaPlaces? Load(string directory)
      {
         string cities = Path.Combine(directory, Cities);

         if (!File.Exists(cities)) return null;

         string regions = Path.Combine(directory, Regions);
         string countries = Path.Combine(directory, Countries);

         using var citiesReader = new StreamReader(cities);
         using var regionsReader = File.Exists(regions) ? new StreamReader(regions) : null;
         using var countriesReader = File.Exists(countries) ? new StreamReader(countries) : null;

         return Read(citiesReader, regionsReader, countriesReader);
      }

      /// <summary>
      /// Reads the places as GeoNames writes them, a line each of columns set apart by tabs.
      /// </summary>
      /// <param name="cities">The places, in the columns of the geoname table.</param>
      /// <param name="regions">The regions, by the code of the country and theirs with a dot between, and their name.</param>
      /// <param name="countries">The countries, by their two letters, with their name in the fifth column.</param>
      public static MediaPlaces Read(TextReader cities, TextReader? regions = null, TextReader? countries = null)
      {
         var regionNames = new Dictionary<string, string>(StringComparer.Ordinal);
         var countryNames = new Dictionary<string, string>(StringComparer.Ordinal);

         for (string? line = regions?.ReadLine(); line != null; line = regions?.ReadLine())
         {
            var columns = line.Split('\t');

            if ((columns.Length >= 2) && (columns[1].Length > 0)) regionNames[columns[0]] = columns[1];
         }

         for (string? line = countries?.ReadLine(); line != null; line = countries?.ReadLine())
         {
            // What the columns are is told in lines starting with a hash
            if (line.StartsWith('#')) continue;

            var columns = line.Split('\t');

            if ((columns.Length >= 5) && (columns[4].Length > 0)) countryNames[columns[0]] = columns[4];
         }

         var places = new MediaPlaces();

         for (string? line = cities.ReadLine(); line != null; line = cities.ReadLine())
         {
            var columns = line.Split('\t');

            // geonameid, name, asciiname, alternatenames, latitude, longitude, feature class,
            // feature code, country code, cc2, admin1 code and the rest that isn't read
            if (columns.Length < 11) continue;

            string name = columns[1];

            if ((name.Length == 0) || (columns[6] != "P") || Left.Contains(columns[7])) continue;

            if (!double.TryParse(columns[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude) ||
                !double.TryParse(columns[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude) ||
                !Valid(latitude, longitude))
            {
               continue;
            }

            string code = columns[8];

            countryNames.TryGetValue(code, out string? country);
            regionNames.TryGetValue(code + "." + columns[10], out string? region);

            int cell = Cell(Row(latitude), Column(longitude));

            (places.cells[cell] ??= []).Add(new Entry((float)latitude, (float)longitude, name, region, country));

            places.Count++;
         }

         return places;
      }

      /// <summary>
      /// Names a location after the place nearest to it: by its city, its region and its country
      /// when it's near one, by the region and the country alone when it's farther from any, and
      /// not at all when it's far from all of them, as out at sea.
      /// </summary>
      /// <param name="latitude">The latitude in degrees, the south being negative.</param>
      /// <param name="longitude">The longitude in degrees, the west being negative.</param>
      public MediaPlace? Nearest(double latitude, double longitude)
      {
         if (!Valid(latitude, longitude)) return null;

         if (Find(latitude, longitude, Near) is Entry near)
         {
            return new MediaPlace(near.Name, near.Region, near.Country);
         }

         if ((Find(latitude, longitude, Far) is Entry far) && ((far.Region != null) || (far.Country != null)))
         {
            return new MediaPlace(null, far.Region, far.Country);
         }

         return null;
      }

      /// <summary>
      /// The place nearest to a location among the ones within as many kilometers of it, which are
      /// looked for in the squares that many kilometers reach into alone.
      /// </summary>
      private Entry? Find(double latitude, double longitude, double within)
      {
         double reach = within / Degree;

         int south = Row(Math.Max(latitude - reach, -90));
         int north = Row(Math.Min(latitude + reach, 90));

         // A degree of longitude is the shorter the closer it is to a pole, so the same distance
         // reaches over more of them, and over all of them around the pole itself
         double shortest = Math.Cos(Math.Min(Math.Abs(latitude) + reach, 90) * Math.PI / 180);
         bool around = (shortest <= 0) || (reach / shortest >= 180);

         int west = around ? 0 : (int)Math.Floor(longitude - reach / shortest);
         int east = around ? 359 : (int)Math.Floor(longitude + reach / shortest);

         Entry? nearest = null;
         double distance = within;

         for (int row = south; row <= north; row++)
         {
            for (int degree = west; degree <= east; degree++)
            {
               var cell = cells[Cell(row, around ? degree : Column(degree))];

               if (cell == null) continue;

               foreach (var entry in cell)
               {
                  double away = Distance(latitude, longitude, entry.Latitude, entry.Longitude);

                  if (away <= distance)
                  {
                     distance = away;
                     nearest = entry;
                  }
               }
            }
         }

         return nearest;
      }

      /// <summary>
      /// The distance between two locations over the surface of the earth, in kilometers.
      /// </summary>
      public static double Distance(double latitude, double longitude, double otherLatitude, double otherLongitude)
      {
         const double Radians = Math.PI / 180;

         double a = Math.Sin((otherLatitude - latitude) * Radians / 2);
         double b = Math.Sin((otherLongitude - longitude) * Radians / 2);
         double h = a * a + Math.Cos(latitude * Radians) * Math.Cos(otherLatitude * Radians) * b * b;

         return 2 * Radius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
      }

      private static bool Valid(double latitude, double longitude)
      {
         return double.IsFinite(latitude) && double.IsFinite(longitude) && (Math.Abs(latitude) <= 90) && (Math.Abs(longitude) <= 180);
      }

      // The row of the squares a latitude is in, from the south pole up
      private static int Row(double latitude) => Math.Clamp((int)Math.Floor(latitude) + 90, 0, 179);

      // The column of the squares a longitude is in, which goes round the earth
      private static int Column(double longitude) => (((int)Math.Floor(longitude) + 180) % 360 + 360) % 360;

      private static int Cell(int row, int column) => row * 360 + column;
   }
}
