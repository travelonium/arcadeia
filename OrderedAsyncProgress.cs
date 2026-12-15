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
   public class OrderedAsyncProgress<T>(Func<T, Task> handler) : IProgress<T>
   {
      private readonly Func<T, Task> _handler = handler ?? throw new ArgumentNullException(nameof(handler));
      private readonly Lock _lock = new();

      // The last of the reports queued, each run after the one before it
      private Task _tail = Task.CompletedTask;

      public void Report(T value)
      {
         // Queue the execution to ensure ordered processing
         lock (_lock) _tail = ProcessAsync(_tail, value);
      }

      private async Task ProcessAsync(Task previous, T value)
      {
         // One that failed doesn't hold up the ones after it
         try { await previous.ConfigureAwait(false); } catch (Exception) { /* told by its own handler */ }

         await _handler(value).ConfigureAwait(false);
      }

      /// <summary>Waits for every report so far to have been handled.</summary>
      public async Task DrainAsync()
      {
         Task tail;

         lock (_lock) tail = _tail;

         try { await tail.ConfigureAwait(false); } catch (Exception) { /* told by its own handler */ }
      }
   }
}
