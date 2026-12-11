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
   /// The type representing where a photo or video file was taken. It has a latitude and a longitude
   /// property in degrees, the south and the west being negative, and multiple ways of supplying
   /// them. A location is a pair of them, so it has neither when either is missing or isn't one.
   /// </summary>
   public class LocationType : IEquatable<LocationType>
   {
      public double? Latitude { get; set; }
      public double? Longitude { get; set; }

      /// <summary>
      /// Initializes a new instance of the <see cref="LocationType"/> class having been supplied
      /// the location inside a string of "latitude,longitude" format, which is the one it's kept
      /// in the index in.
      /// </summary>
      /// <param name="location">The location with latitude and longitude separated using ','.</param>
      public LocationType(string? location)
      {
         var parts = location?.Split(',');

         if ((parts?.Length == 2) &&
             double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude) &&
             double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude) &&
             Within(latitude, longitude))
         {
            Latitude = latitude;
            Longitude = longitude;
         }
      }

      /// <summary>
      /// Initializes a new instance of the <see cref="LocationType"/> class having been supplied
      /// the latitude and the longitude.
      /// </summary>
      /// <param name="latitude">The latitude.</param>
      /// <param name="longitude">The longitude.</param>
      public LocationType(double? latitude, double? longitude)
      {
         if (latitude.HasValue && longitude.HasValue && Within(latitude.Value, longitude.Value))
         {
            Latitude = latitude;
            Longitude = longitude;
         }
      }

      /// <summary>
      /// Parameterless constructor of the location of a file that doesn't say where it was taken.
      /// </summary>
      public LocationType()
      {

      }

      /// <summary>
      /// Whether there's a location, which takes both a latitude and a longitude on the earth.
      /// </summary>
      public bool Valid => Latitude.HasValue && Longitude.HasValue && Within(Latitude.Value, Longitude.Value);

      /// <summary>
      /// Returns a <see cref="System.String" /> that represents this instance.
      /// </summary>
      /// <returns>
      /// A <see cref="System.String" /> that represents this instance. The format in which the
      /// location is returned is "latitude,longitude", as 59.3293,18.0686, whatever the language
      /// of the server, and it's empty when there's none.
      /// </returns>
      public override string ToString()
      {
         if (!Valid) return "";

         return string.Create(CultureInfo.InvariantCulture, $"{Latitude:0.#######},{Longitude:0.#######}");
      }

      public bool Equals(LocationType? other)
      {
         if (other is null)
         {
            return false;
         }

         // Optimization for a common success case.
         if (Object.ReferenceEquals(this, other))
         {
            return true;
         }

         // If run-time types are not exactly the same, return false.
         if (this.GetType() != other.GetType())
         {
            return false;
         }

         // Return true if the fields match.
         return (Latitude == other.Latitude) && (Longitude == other.Longitude);
      }

      public static bool operator ==(LocationType? lhs, LocationType? rhs)
      {
         if (lhs is null)
         {
            if (rhs is null)
            {
               return true;
            }

            // Only the left side is null.
            return false;
         }

         // Equals handles case of null on right side.
         return lhs.Equals(rhs);
      }

      public static bool operator !=(LocationType? lhs, LocationType? rhs) => !(lhs == rhs);

      public override bool Equals(object? obj)
      {
         return Equals(obj as LocationType);
      }

      public override int GetHashCode()
      {
         return HashCode.Combine(Latitude, Longitude);
      }

      private static bool Within(double latitude, double longitude)
      {
         return double.IsFinite(latitude) && double.IsFinite(longitude) && (Math.Abs(latitude) <= 90) && (Math.Abs(longitude) <= 180);
      }
   }
}
