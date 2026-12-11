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

using Microsoft.Extensions.Options;
using Arcadeia.Configuration;

namespace Arcadeia.Services
{
   public class PlaceService(IOptionsMonitor<Settings> settings, ILogger<PlaceService> logger) : IPlaceService
   {
      // How long the places that weren't found are left alone before they're looked for again,
      // as they're asked for with every file of a scan
      private static readonly TimeSpan Retry = TimeSpan.FromMinutes(1);

      private readonly Lock gate = new();

      private MediaPlaces? places;

      // The directory the places were last looked for in, and when
      private string? directory;
      private DateTime looked = DateTime.MinValue;

      public bool Available => Places() != null;

      public MediaPlace? Find(double latitude, double longitude)
      {
         return Places()?.Nearest(latitude, longitude);
      }

      /// <summary>
      /// The places of the directory of the settings, which are read the first time they're asked
      /// for and again when the directory is another.
      /// </summary>
      private MediaPlaces? Places()
      {
         string current = settings.CurrentValue.Places.Path ?? "";

         lock (gate)
         {
            if (current == directory)
            {
               if ((places != null) || (DateTime.UtcNow - looked < Retry)) return places;
            }

            bool again = (current == directory);

            directory = current;
            looked = DateTime.UtcNow;
            places = null;

            if (current.Length == 0) return null;

            try
            {
               places = MediaPlaces.Load(current);

               if (places != null)
               {
                  logger.LogInformation("Read {} Places Of: {}", places.Count, current);
               }
               else if (!again)
               {
                  logger.LogWarning("No Places To Name The Locations After In: {}", current);
               }
            }
            catch (Exception e)
            {
               if (!again) logger.LogWarning("Failed To Read The Places Of: {}, Because: {}", current, e.Message);
            }

            return places;
         }
      }
   }
}
