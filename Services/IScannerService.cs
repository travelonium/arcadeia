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
      bool Updating { get; }

      bool Scanning { get; }

      bool Cleaning { get; }

      public Task RestartAsync(CancellationToken cancellationToken);

      public Task ScanAsync(string uuid, string path, string type, CancellationToken cancellationToken);

      /// <param name="path">The folder to update the entries of alone, or nothing for all of the library.</param>
      public Task UpdateAsync(string uuid, CancellationToken cancellationToken, string? path = null);

      public Task CleanupAsync(string uuid, CancellationToken cancellationToken);

      /// <summary>Queues an immediate scan of every available folder, the same as StartupScan.</summary>
      public void QueueScan();

      /// <summary>
      /// Queues an immediate scan of one folder and all there is in it, which finds its new and
      /// its changed files. The entries of the ones no longer there are left to an update of it.
      /// </summary>
      /// <param name="path">The full path of the folder, which is to be there and in one of the folders that are scanned.</param>
      /// <returns>Whether it was queued, which it isn't of a folder that isn't one to scan.</returns>
      public bool QueueScan(string path);

      /// <summary>Queues an immediate library update, the same as StartupUpdate.</summary>
      public void QueueUpdate();

      /// <summary>
      /// Queues an immediate update of the entries of one folder and of all there is in it.
      /// </summary>
      /// <param name="path">The full path of the folder, which is to be in one of the folders that are scanned, whether it's still there or not.</param>
      /// <returns>Whether it was queued, which it isn't of a folder that isn't one to update.</returns>
      public bool QueueUpdate(string path);

      /// <summary>Queues an immediate thumbnails database cleanup, the same as StartupCleanup.</summary>
      public void QueueCleanup();
   }
}
