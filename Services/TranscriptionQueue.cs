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

using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Arcadeia.Services
{
   /// <summary>
   /// A minimal, independently-consumable queue of media file Ids awaiting transcription. Deliberately
   /// separate from the IBackgroundTaskQueue used by the ScannerService, which serializes its tasks
   /// through a single consumer and debounces by key for FileSystemWatcher event coalescing, neither
   /// of which is appropriate for low-concurrency, CPU-bound transcription work.
   /// </summary>
   public class TranscriptionQueue : ITranscriptionQueue
   {
      private readonly Channel<string> _channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
      {
         SingleReader = false,
         SingleWriter = false,
      });

      // Tracks Ids that are either sitting in the channel or actively being transcribed, so the same
      // file isn't enqueued twice (e.g. touched by both a scan and a FileSystemWatcher event).
      private readonly ConcurrentDictionary<string, byte> _queued = new();

      public void Enqueue(string id)
      {
         if (string.IsNullOrEmpty(id)) return;

         if (_queued.TryAdd(id, 0))
         {
            _channel.Writer.TryWrite(id);
         }
      }

      public IAsyncEnumerable<string> DequeueAllAsync(CancellationToken cancellationToken)
      {
         return _channel.Reader.ReadAllAsync(cancellationToken);
      }

      public void Complete(string id)
      {
         _queued.TryRemove(id, out _);

         bool demanded = _demanded.TryRemove(id, out _);
         bool running = _running.TryRemove(id, out _);

         _progress.TryRemove(id, out _);

         if (demanded || running) Notify(id);
      }

      public event Action<string>? Changed;

      // Tells whoever listens that where the transcription of a video is at has changed, of which
      // nothing that goes wrong with them is to stop the transcribing.
      private void Notify(string id)
      {
         try
         {
            Changed?.Invoke(id);
         }
         catch (Exception)
         {
         }
      }

      // The Ids asked for on their own, apart from the ones enqueued with the rest: these are
      // transcribed whether transcription is enabled or not, by a worker of their own.
      private readonly Channel<string> _demands = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
      {
         SingleReader = false,
         SingleWriter = false,
      });

      // The Ids asked for on their own that have yet to finish, the ones being transcribed by
      // either kind of worker, and what came of the ones asked for that have finished.
      private readonly ConcurrentDictionary<string, byte> _demanded = new();
      private readonly ConcurrentDictionary<string, byte> _running = new();
      private readonly ConcurrentDictionary<string, TranscriptOutcome> _outcomes = new();

      // How far the ones being transcribed are, in percent, of those that have said.
      private readonly ConcurrentDictionary<string, int> _progress = new();

      // What came of as many is kept before it's all forgotten: it's told once, to whoever asked.
      internal const int MaximumOutcomes = 1024;

      public bool Demand(string id)
      {
         if (string.IsNullOrEmpty(id)) return false;

         if (!_demanded.TryAdd(id, 0)) return false;

         // as one enqueued too, so that a scan doesn't enqueue it again while it waits
         _queued.TryAdd(id, 0);
         _outcomes.TryRemove(id, out _);
         _demands.Writer.TryWrite(id);

         Notify(id);

         return true;
      }

      public IAsyncEnumerable<string> DequeueDemandedAsync(CancellationToken cancellationToken)
      {
         return _demands.Reader.ReadAllAsync(cancellationToken);
      }

      public bool TryStart(string id, bool demanded = false)
      {
         if (string.IsNullOrEmpty(id)) return false;

         // one no longer waiting was transcribed meanwhile, by the other kind of worker
         var waiting = demanded ? _demanded : _queued;

         if (!waiting.ContainsKey(id) || !_running.TryAdd(id, 0)) return false;

         // how far the one before it got is nothing to this one
         _progress.TryRemove(id, out _);

         Notify(id);

         return true;
      }

      public void Complete(string id, TranscriptOutcome outcome)
      {
         if (string.IsNullOrEmpty(id)) return;

         if (_outcomes.Count >= MaximumOutcomes) _outcomes.Clear();

         _outcomes[id] = outcome;

         Complete(id);
      }

      public TranscriptionState State(string id)
      {
         if (string.IsNullOrEmpty(id)) return TranscriptionState.Idle;
         if (_running.ContainsKey(id)) return TranscriptionState.Running;
         if (_demanded.ContainsKey(id)) return TranscriptionState.Queued;

         return TranscriptionState.Idle;
      }

      public TranscriptOutcome? Outcome(string id)
      {
         return (!string.IsNullOrEmpty(id) && _outcomes.TryGetValue(id, out var outcome)) ? outcome : null;
      }

      public void Report(string id, int progress)
      {
         if (string.IsNullOrEmpty(id)) return;

         // of one that's done already it comes too late, as a line read after it was stopped
         if (!_running.ContainsKey(id)) return;

         progress = Math.Clamp(progress, 0, 100);

         bool changed = false;

         _progress.AddOrUpdate(id,
            _ => { changed = true; return progress; },
            (_, current) => { changed = progress != current; return progress; });

         // it finished meanwhile, and how far it was isn't kept for the next time it's transcribed
         if (!_running.ContainsKey(id))
         {
            _progress.TryRemove(id, out _);

            return;
         }

         if (changed) Notify(id);
      }

      public int? Progress(string id)
      {
         if (string.IsNullOrEmpty(id) || !_running.ContainsKey(id)) return null;

         return _progress.TryGetValue(id, out var progress) ? progress : null;
      }
   }
}
