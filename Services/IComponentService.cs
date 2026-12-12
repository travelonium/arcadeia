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
   /// The tools the application runs, such as FFmpeg and yt-dlp: the versions they're of, the
   /// newer ones there are of them and the updating of the ones that can be.
   /// </summary>
   public interface IComponentService : IHostedService
   {
      /// <summary>The version in use of each component, by its name, null when it isn't there.</summary>
      Task<Dictionary<string, string?>> Versions();

      /// <summary>What's known of a newer version of each component, by its name.</summary>
      Task<Dictionary<string, ComponentService.Status>> Updates();

      /// <summary>
      /// Starts updating a component to its latest version, which goes on after this returns and
      /// is followed by asking for the updates.
      /// </summary>
      ComponentService.Start Update(string name);
   }
}
