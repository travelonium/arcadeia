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
using Arcadeia.Solr;

namespace Arcadeia.Services
{
   /// <summary>
   /// Transcribes video files in the background using whisper.cpp, decoupled from the
   /// ScannerService's per-file scan pipeline so that CPU-bound transcription never blocks or slows
   /// down scanning. Embedded subtitle streams are handled separately, inline during scanning - see
   /// VideoFile.DetectSubtitles() - since they're cheap and don't need whisper at all.
   /// </summary>
   public class TranscriptionService(IServiceProvider services,
                                     IMediaLibraryProvider libraries,
                                     ILogger<TranscriptionService> logger,
                                     ITranscriptionQueue queue,
                                     IOptionsMonitor<Settings> settings,
                                     IHostApplicationLifetime applicationLifetime) : ITranscriptionService
   {
      private readonly List<Task> _workers = [];
      private readonly IServiceProvider _services = services;
      private readonly IMediaLibraryProvider _libraries = libraries;

      /// <summary>
      /// The library and the id of a video the queue knows by its key, the library being null
      /// when it's gone with its user since.
      /// </summary>
      private (IMediaLibrary? Library, string Id) Resolve(string key)
      {
         var (core, id) = TranscriptionKey.Parse(key);

         return (_libraries.For(core), id);
      }
      private readonly ILogger<TranscriptionService> _logger = logger;
      private readonly ITranscriptionQueue _queue = queue;
      private readonly IOptionsMonitor<Settings> _settings = settings;
      private readonly IHostApplicationLifetime _applicationLifetime = applicationLifetime;

      // Serializes StartWorkers()/StopWorkersAsync() transitions, since both the initial StartAsync()
      // call and every subsequent live settings change funnel through ApplyEnabledStateAsync().
      private readonly SemaphoreSlim _transitionLock = new(1, 1);

      private CancellationTokenSource? _cancellationTokenSource;
      private IDisposable? _onChange;
      private bool _running;

      // The worker of the videos asked for on their own, which runs whether transcription is
      // enabled or not, until the application stops.
      private CancellationTokenSource? _demandedCancellationTokenSource;
      private Task? _demandedWorker;

      // Tells the UI of a video whose transcription has changed, so that it needn't keep asking.
      private void OnChanged(string key)
      {
         var notifications = _services.GetService<NotificationService>();

         if (notifications is null) return;

         var (library, id) = Resolve(key);

         if (library is null) return;

         var owner = library.Folders.Owner;

         _ = Task.Run(async () =>
         {
            try
            {
               await notifications.TranscriptionChangedAsync(owner, id);
            }
            catch (Exception e)
            {
               _logger.LogDebug("Failed To Notify Of The Transcription Of: {}, Because: {}", id, e.Message);
            }
         });
      }

      public async Task StartAsync(CancellationToken cancellationToken)
      {
         _queue.Changed += OnChanged;

         _demandedCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(_applicationLifetime.ApplicationStopping);

         var demanded = _demandedCancellationTokenSource.Token;

         _demandedWorker = Task.Run(() => RunDemandedAsync(_queue, TranscribeDemanded, _logger, demanded), demanded);

         // React to Transcription.Enabled being toggled live via the Settings API, rather than only
         // consulting it once here - otherwise enabling transcription after having started with it
         // disabled would silently do nothing, since the worker pool would never get created.
         _onChange = _settings.OnChange((settings, name) => { _ = ApplyEnabledStateSafelyAsync(); });

         await ApplyEnabledStateAsync();

         if (!_running)
         {
            _logger.LogInformation("Transcription Service Disabled.");
         }
      }

      public async Task StopAsync(CancellationToken cancellationToken)
      {
         _onChange?.Dispose();

         _demandedCancellationTokenSource?.Cancel();

         await StopWorkersAsync(cancellationToken);

         if (_demandedWorker is not null)
         {
            try
            {
               await _demandedWorker.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
         }

         _queue.Changed -= OnChanged;
      }

      /// <summary>
      /// Transcribes the videos asked for on their own as they come, one at a time, until it's
      /// cancelled. One being transcribed already, or transcribed meanwhile, is skipped.
      /// </summary>
      /// <param name="queue">The queue they're asked for through.</param>
      /// <param name="transcribe">Transcribes the video of an Id and stores what came of it.</param>
      /// <param name="logger">The logger to use.</param>
      /// <param name="cancellationToken">Stops it once the video it's at is done.</param>
      internal static async Task RunDemandedAsync(ITranscriptionQueue queue, Func<string, TranscriptOutcome> transcribe, ILogger logger, CancellationToken cancellationToken)
      {
         try
         {
            await foreach (var id in queue.DequeueDemandedAsync(cancellationToken))
            {
               if (!queue.TryStart(id, demanded: true)) continue;

               TranscriptOutcome outcome = TranscriptOutcome.Failed;

               try
               {
                  logger.LogInformation("Transcribing On Demand: {}", id);

                  outcome = transcribe(id);

                  logger.LogInformation("Transcribed On Demand: {}, Outcome: {}", id, outcome);
               }
               catch (Exception e)
               {
                  logger.LogWarning("Failed To Transcribe: {}, Because: {}", id, e.Message);
               }
               finally
               {
                  queue.Complete(id, outcome);
               }
            }
         }
         catch (OperationCanceledException)
         {
         }
      }

      /// <summary>
      /// Transcribes a video asked for on its own, whether transcription is enabled or not. What
      /// came of it is stored in the video as it's stored by then rather than as it was before,
      /// which a view or a rename during the many minutes it may take would otherwise be lost to.
      /// </summary>
      private TranscriptOutcome TranscribeDemanded(string key)
      {
         TranscriptOutcome outcome;
         string transcript;
         string? language, segments;

         var (library, id) = Resolve(key);

         // Gone with its user, or hidden from them since it was asked for
         if (library is null || library.Find(id) is null) return TranscriptOutcome.Failed;

         using (var container = library.UpdateMediaContainer(id: id, type: "Video"))
         {
            if (container is not VideoFile video) return TranscriptOutcome.Failed;

            outcome = video.Transcribe(out transcript, out language, out segments);
         }

         // It may have been hidden from the user while it was listened to, which is long
         if (library.Find(id) is null) return TranscriptOutcome.Failed;

         using (var container = library.UpdateMediaContainer(id: id, type: "Video"))
         {
            if (container is VideoFile video)
            {
               video.StoreTranscript(outcome, transcript, language, segments);
            }
         }

         return outcome;
      }

      private async Task ApplyEnabledStateSafelyAsync()
      {
         try
         {
            await ApplyEnabledStateAsync();
         }
         catch (Exception e)
         {
            _logger.LogWarning("Failed To Apply Transcription Settings Change, Because: {}", e.Message);
         }
      }

      private async Task ApplyEnabledStateAsync()
      {
         await _transitionLock.WaitAsync();

         try
         {
            bool enabled = _settings.CurrentValue.Transcription.Enabled;

            if (enabled && !_running)
            {
               StartWorkers();
            }
            else if (!enabled && _running)
            {
               await StopWorkersAsync();
            }
         }
         finally
         {
            _transitionLock.Release();
         }
      }

      private void StartWorkers()
      {
         _logger.LogInformation("Starting Transcription Service...");

         _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(_applicationLifetime.ApplicationStopping);
         _workers.Clear();

         int parallelTasks = Math.Max(1, _settings.CurrentValue.Transcription.ParallelTasks);

         for (int i = 0; i < parallelTasks; i++)
         {
            _workers.Add(Task.Run(() => WorkerAsync(_cancellationTokenSource.Token), _cancellationTokenSource.Token));
         }

         if (_settings.CurrentValue.Transcription.CatchUpOnStartup)
         {
            _workers.Add(Task.Run(() => CatchUpAsync(_cancellationTokenSource.Token), _cancellationTokenSource.Token));
         }

         _running = true;

         _logger.LogInformation("Transcription Service Started.");
      }

      private async Task StopWorkersAsync(CancellationToken cancellationToken = default)
      {
         if (!_running) return;

         _logger.LogInformation("Stopping Transcription Service...");

         _cancellationTokenSource?.Cancel();

         try
         {
            await Task.WhenAll(_workers).WaitAsync(cancellationToken);
         }
         catch (OperationCanceledException)
         {
         }

         _running = false;

         _logger.LogInformation("Transcription Service Stopped.");
      }

      private async Task WorkerAsync(CancellationToken cancellationToken)
      {
         try
         {
            await foreach (var id in _queue.DequeueAllAsync(cancellationToken))
            {
               // being transcribed already, or transcribed meanwhile, as one asked for on its own
               if (!_queue.TryStart(id)) continue;

               try
               {
                  _logger.LogDebug("Transcribing: {}", id);

                  var (library, video_id) = Resolve(id);

                  // the library of a user who's been deleted since
                  if (library is null || library.Find(video_id) is null) continue;

                  using var container = library.UpdateMediaContainer(id: video_id, type: "Video");

                  if (container is VideoFile video)
                  {
                     video.GenerateTranscript(force: true);
                  }
               }
               catch (Exception e)
               {
                  _logger.LogWarning("Failed To Transcribe: {}, Because: {}", id, e.Message);
               }
               finally
               {
                  _queue.Complete(id);
               }
            }
         }
         catch (OperationCanceledException)
         {
         }
      }

      /// <summary>
      /// Queues every video still missing a transcript. This both survives restarts (the in-memory
      /// queue doesn't persist across them) and acts as the retry mechanism for videos whose previous
      /// transcription attempt crashed or timed out, since "still missing a transcript" is the same
      /// condition either way.
      /// </summary>
      private async Task CatchUpAsync(CancellationToken cancellationToken)
      {
         try
         {
            foreach (var library in _libraries.All)
            {
               var documents = library.Index.Get("type:Video AND -transcript:*");

               _logger.LogInformation("Queuing {} Video(s) Missing A Transcript...", documents.Count);

               foreach (var document in documents)
               {
                  cancellationToken.ThrowIfCancellationRequested();

                  if (!string.IsNullOrEmpty(document.Id))
                  {
                     _queue.Enqueue(library.Key(document.Id));
                  }
               }
            }

            await Task.CompletedTask;
         }
         catch (OperationCanceledException)
         {
         }
         catch (Exception e)
         {
            _logger.LogWarning("Failed To Queue Missing Transcripts, Because: {}", e.Message);
         }
      }
   }
}
