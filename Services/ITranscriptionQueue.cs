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
   /// What came of transcribing a video: a transcript, no speech in its audio, no audio at all, or
   /// a failure of whisper.cpp or of FFmpeg.
   /// </summary>
   public enum TranscriptOutcome { Transcribed, NoSpeech, NoAudio, Failed }

   /// <summary>
   /// Where the transcription of a video is at: not asked for, waiting for its turn, or running.
   /// </summary>
   public enum TranscriptionState { Idle, Queued, Running }

   public interface ITranscriptionQueue
   {
      /// <summary>
      /// Enqueues a media file, identified by its Id, for transcription. A no-op if the same Id is
      /// already queued or being processed.
      /// </summary>
      void Enqueue(string id);

      /// <summary>
      /// Asynchronously enumerates the Ids queued for transcription as they become available.
      /// </summary>
      IAsyncEnumerable<string> DequeueAllAsync(CancellationToken cancellationToken);

      /// <summary>
      /// Marks the transcription of the given Id as finished, allowing it to be enqueued again.
      /// </summary>
      void Complete(string id);

      /// <summary>
      /// Asks for a video to be transcribed on its own, whether transcription is enabled or not.
      /// It's transcribed ahead of the ones enqueued, one asked for at a time.
      /// </summary>
      /// <returns>False if it's asked for already and has yet to finish.</returns>
      bool Demand(string id);

      /// <summary>
      /// Asynchronously enumerates the Ids asked for with <see cref="Demand"/> as they come.
      /// </summary>
      IAsyncEnumerable<string> DequeueDemandedAsync(CancellationToken cancellationToken);

      /// <summary>
      /// Claims an Id that was dequeued for transcribing it, so that it's never transcribed twice
      /// at once. It's to be skipped, without completing it, when this returns false: it's being
      /// transcribed already, or was meanwhile by whoever else it was waiting for.
      /// </summary>
      /// <param name="demanded">Whether it was dequeued of the ones asked for on their own.</param>
      bool TryStart(string id, bool demanded = false);

      /// <summary>
      /// Marks the transcription of the given Id as finished and keeps what came of it.
      /// </summary>
      void Complete(string id, TranscriptOutcome outcome);

      /// <summary>
      /// Raised with the Id of a video whenever where its transcription is at changes: it's asked
      /// for on its own, it starts, by either kind of worker, or it finishes.
      /// </summary>
      event Action<string>? Changed;

      /// <summary>
      /// Where the transcription of the given Id is at. One enqueued with the rest is idle until
      /// it's running, as it may wait for as long as transcription is disabled.
      /// </summary>
      TranscriptionState State(string id);

      /// <summary>
      /// What came of the last transcription of the given Id, if it's known: it's kept in memory
      /// alone, and forgotten when it's asked for again.
      /// </summary>
      TranscriptOutcome? Outcome(string id);

      /// <summary>
      /// Tells how far the transcription of the given Id is, in percent. It's taken of one that's
      /// running alone, and raises <see cref="Changed"/> when it's other than it was told to be.
      /// </summary>
      void Report(string id, int progress);

      /// <summary>
      /// How far the transcription of the given Id is, in percent, or null of one that isn't
      /// running or that has yet to say: its audio is read first, of which nothing is told.
      /// </summary>
      int? Progress(string id);
   }
}
