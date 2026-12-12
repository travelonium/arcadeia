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
   public interface IScannerService: IHostedService
   {
      bool Scanning { get; }

      bool Cleaning { get; }

      public Task RestartAsync(CancellationToken cancellationToken);

      /// <param name="asked">The folder that was asked for when it's gone and the one above it is scanned in its place, which is the only one a manual scan then holds nothing back of.</param>
      public Task ScanAsync(string uuid, IMediaLibrary library, string path, string type, CancellationToken cancellationToken, string? asked = null);

      public Task CleanupAsync(string uuid, CancellationToken cancellationToken);

      /// <summary>
      /// Queues an immediate scan of every available folder, the same as StartupScan. It finds
      /// their new and their changed files and removes the entries of the ones no longer there.
      /// </summary>
      public void QueueScan(IMediaLibrary library);

      /// <summary>
      /// Queues an immediate scan of one folder and all there is in it. A folder that's gone is
      /// scanned by the nearest one above it that's there, which removes its entries and holds
      /// back the rest of what's gone as an automatic scan does.
      /// </summary>
      /// <param name="path">The full path of the folder, which is to be in one of the folders that are scanned.</param>
      /// <returns>Whether it was queued, which it isn't of a folder that isn't one to scan.</returns>
      public bool QueueScan(IMediaLibrary library, string path);

      /// <summary>
      /// Has the folders of the libraries watched and added to them as they are now, which is
      /// for when a user or what's assigned to them has changed. Nothing is scanned by it.
      /// </summary>
      public void Refresh();

      /// <summary>Queues an immediate thumbnails database cleanup, the same as StartupCleanup.</summary>
      public void QueueCleanup();
   }
}
