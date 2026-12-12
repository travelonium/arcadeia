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

namespace Arcadeia
{
   /// <summary>
   /// What the transcription queue knows a video by: the core of its library and its id in it,
   /// as the videos of all the users wait in the one queue.
   /// </summary>
   public static class TranscriptionKey
   {
      public static string Of(string core, string id) => $"{core}/{id}";

      /// <summary>The core and the id of a key. A key with no core in it is of the default one.</summary>
      public static (string? Core, string Id) Parse(string key)
      {
         var index = key.IndexOf('/');

         return index < 0 ? (null, key) : (key[..index], key[(index + 1)..]);
      }
   }
}
