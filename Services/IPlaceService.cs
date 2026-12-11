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

namespace Arcadeia.Services
{
   /// <summary>
   /// Names the locations the photos and the videos were taken at, after the places of GeoNames
   /// kept on the server, see MediaPlaces. Nothing of a location leaves the server for it.
   /// </summary>
   public interface IPlaceService
   {
      /// <summary>
      /// Whether there are places to name a location after, which there are none of as long as
      /// the files of GeoNames aren't where the settings have them.
      /// </summary>
      bool Available { get; }

      /// <summary>
      /// Names a location after the place nearest to it.
      /// </summary>
      /// <param name="latitude">The latitude in degrees, the south being negative.</param>
      /// <param name="longitude">The longitude in degrees, the west being negative.</param>
      /// <returns>The place, or nothing when the location is far from any or there are no places.</returns>
      MediaPlace? Find(double latitude, double longitude);
   }
}
