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

using Xunit;
using Arcadeia.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Arcadeia.Tests
{
    public class TranscriptionQueueTests
    {
        private static CancellationToken Timeout(int milliseconds = 2000) => new CancellationTokenSource(milliseconds).Token;

        // ── Enqueue / DequeueAllAsync ────────────────────────────────────────────

        [Fact]
        public async Task Enqueue_ThenDequeueAllAsync_YieldsTheId()
        {
            var queue = new TranscriptionQueue();
            queue.Enqueue("abc123");

            await using var enumerator = queue.DequeueAllAsync(Timeout()).GetAsyncEnumerator();

            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal("abc123", enumerator.Current);
        }

        [Fact]
        public async Task Enqueue_MultipleIds_YieldsThemInOrder()
        {
            var queue = new TranscriptionQueue();
            queue.Enqueue("first");
            queue.Enqueue("second");

            await using var enumerator = queue.DequeueAllAsync(Timeout()).GetAsyncEnumerator();

            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal("first", enumerator.Current);
            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal("second", enumerator.Current);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Enqueue_NullOrEmpty_DoesNotThrow(string? id)
        {
            var queue = new TranscriptionQueue();

            queue.Enqueue(id!);
        }

        // ── Deduplication ─────────────────────────────────────────────────────────

        [Fact]
        public async Task Enqueue_SameIdTwiceWithoutComplete_OnlyYieldsOnce()
        {
            var queue = new TranscriptionQueue();
            queue.Enqueue("dup");
            queue.Enqueue("dup");
            queue.Enqueue("other");

            await using var enumerator = queue.DequeueAllAsync(Timeout()).GetAsyncEnumerator();

            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal("dup", enumerator.Current);
            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal("other", enumerator.Current);

            // The duplicate "dup" enqueue must not have produced a second channel entry.
            await using var probe = queue.DequeueAllAsync(Timeout(200)).GetAsyncEnumerator();
            await Assert.ThrowsAsync<OperationCanceledException>(() => probe.MoveNextAsync().AsTask());
        }

        [Fact]
        public async Task Complete_AllowsTheSameIdToBeEnqueuedAgain()
        {
            var queue = new TranscriptionQueue();
            queue.Enqueue("id");

            await using var enumerator = queue.DequeueAllAsync(Timeout()).GetAsyncEnumerator();
            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal("id", enumerator.Current);

            queue.Complete("id");
            queue.Enqueue("id");

            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal("id", enumerator.Current);
        }

        [Fact]
        public void Complete_UnknownId_DoesNotThrow()
        {
            var queue = new TranscriptionQueue();

            queue.Complete("never-enqueued");
        }

        // ── Demand: a video asked for on its own ─────────────────────────────────

        [Fact]
        public async Task Demand_YieldsTheIdAmongTheOnesAskedFor_AndNotAmongTheRest()
        {
            var queue = new TranscriptionQueue();

            Assert.True(queue.Demand("clip"));

            await using var demanded = queue.DequeueDemandedAsync(Timeout()).GetAsyncEnumerator();
            Assert.True(await demanded.MoveNextAsync());
            Assert.Equal("clip", demanded.Current);

            await using var rest = queue.DequeueAllAsync(Timeout(200)).GetAsyncEnumerator();
            await Assert.ThrowsAsync<OperationCanceledException>(() => rest.MoveNextAsync().AsTask());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Demand_NoId_IsRefused(string? id)
        {
            var queue = new TranscriptionQueue();

            Assert.False(queue.Demand(id!));
            Assert.False(queue.TryStart(id!, demanded: true));
            Assert.Equal(TranscriptionState.Idle, queue.State(id!));
            Assert.Null(queue.Outcome(id!));
        }

        [Fact]
        public void Demand_Twice_IsRefusedUntilItHasFinished()
        {
            var queue = new TranscriptionQueue();

            Assert.True(queue.Demand("clip"));
            Assert.False(queue.Demand("clip"));
            Assert.True(queue.TryStart("clip", demanded: true));
            Assert.False(queue.Demand("clip"));

            queue.Complete("clip", TranscriptOutcome.Transcribed);

            Assert.True(queue.Demand("clip"));
        }

        [Fact]
        public void State_FollowsAVideoAskedFor_FromWaitingToRunningToDone()
        {
            var queue = new TranscriptionQueue();

            Assert.Equal(TranscriptionState.Idle, queue.State("clip"));

            queue.Demand("clip");
            Assert.Equal(TranscriptionState.Queued, queue.State("clip"));

            Assert.True(queue.TryStart("clip", demanded: true));
            Assert.Equal(TranscriptionState.Running, queue.State("clip"));

            queue.Complete("clip", TranscriptOutcome.NoSpeech);
            Assert.Equal(TranscriptionState.Idle, queue.State("clip"));
            Assert.Equal(TranscriptOutcome.NoSpeech, queue.Outcome("clip"));
        }

        [Fact]
        public void State_OfOneEnqueuedWithTheRest_IsIdleUntilItRuns()
        {
            // it may wait for as long as transcription is disabled, which isn't to be told as waiting
            var queue = new TranscriptionQueue();
            queue.Enqueue("clip");

            Assert.Equal(TranscriptionState.Idle, queue.State("clip"));

            Assert.True(queue.TryStart("clip"));
            Assert.Equal(TranscriptionState.Running, queue.State("clip"));

            queue.Complete("clip");
            Assert.Equal(TranscriptionState.Idle, queue.State("clip"));
            Assert.Null(queue.Outcome("clip"));
        }

        [Fact]
        public void Outcome_IsForgotten_WhenTheVideoIsAskedForAgain()
        {
            var queue = new TranscriptionQueue();
            queue.Demand("clip");
            queue.TryStart("clip", demanded: true);
            queue.Complete("clip", TranscriptOutcome.Failed);

            Assert.Equal(TranscriptOutcome.Failed, queue.Outcome("clip"));

            queue.Demand("clip");

            Assert.Null(queue.Outcome("clip"));
        }

        [Fact]
        public void Outcome_OfManyVideos_IsForgottenRatherThanKeptForEver()
        {
            var queue = new TranscriptionQueue();

            for (int index = 0; index <= TranscriptionQueue.MaximumOutcomes; index++)
            {
                queue.Complete($"clip-{index}", TranscriptOutcome.Transcribed);
            }

            Assert.Null(queue.Outcome("clip-0"));
            Assert.Equal(TranscriptOutcome.Transcribed, queue.Outcome($"clip-{TranscriptionQueue.MaximumOutcomes}"));
        }

        [Fact]
        public void TryStart_OfOneBeingTranscribedAlready_IsRefusedToEitherKindOfWorker()
        {
            var queue = new TranscriptionQueue();
            queue.Enqueue("clip");
            queue.Demand("clip");

            Assert.True(queue.TryStart("clip"));
            Assert.False(queue.TryStart("clip", demanded: true));
            Assert.False(queue.TryStart("clip"));

            queue.Complete("clip");

            // and of one transcribed meanwhile, which waits no longer
            Assert.False(queue.TryStart("clip", demanded: true));
            Assert.False(queue.TryStart("clip"));
        }

        [Fact]
        public void TryStart_OfOneNeverAskedFor_IsRefused()
        {
            var queue = new TranscriptionQueue();
            queue.Enqueue("enqueued");
            queue.Demand("demanded");

            Assert.False(queue.TryStart("unknown"));
            Assert.False(queue.TryStart("unknown", demanded: true));
            Assert.False(queue.TryStart("enqueued", demanded: true));
            // one asked for on its own counts as enqueued too, so that a scan doesn't add it again
            Assert.True(queue.TryStart("demanded"));
        }

        [Fact]
        public async Task Demand_OfOneEnqueued_LeavesTheOneEnqueuedToBeSkippedOnceItIsDone()
        {
            var queue = new TranscriptionQueue();
            queue.Enqueue("clip");
            queue.Demand("clip");

            Assert.True(queue.TryStart("clip", demanded: true));
            queue.Complete("clip", TranscriptOutcome.Transcribed);

            await using var rest = queue.DequeueAllAsync(Timeout()).GetAsyncEnumerator();
            Assert.True(await rest.MoveNextAsync());
            Assert.Equal("clip", rest.Current);
            Assert.False(queue.TryStart(rest.Current));
        }

        [Fact]
        public async Task Enqueue_OfOneAskedFor_AddsNothing()
        {
            var queue = new TranscriptionQueue();
            queue.Demand("clip");
            queue.Enqueue("clip");

            await using var rest = queue.DequeueAllAsync(Timeout(200)).GetAsyncEnumerator();
            await Assert.ThrowsAsync<OperationCanceledException>(() => rest.MoveNextAsync().AsTask());
        }

        // ── Changed: what the UI is told of ──────────────────────────────────────

        [Fact]
        public void Changed_IsRaised_WhenAVideoIsAskedFor_Starts_AndFinishes()
        {
            var queue = new TranscriptionQueue();
            var changed = new List<string>();
            queue.Changed += changed.Add;

            queue.Demand("clip");
            Assert.Equal(["clip"], changed);

            // asked for again while it waits, nothing has changed
            queue.Demand("clip");
            Assert.Equal(["clip"], changed);

            queue.TryStart("clip", demanded: true);
            Assert.Equal(["clip", "clip"], changed);

            // refused, as it's running already
            queue.TryStart("clip", demanded: true);
            Assert.Equal(["clip", "clip"], changed);

            queue.Complete("clip", TranscriptOutcome.Transcribed);
            Assert.Equal(["clip", "clip", "clip"], changed);
            // what came of it is there to be asked for by the time it's told
            Assert.Equal(TranscriptOutcome.Transcribed, queue.Outcome("clip"));
        }

        [Fact]
        public void Changed_IsRaised_OfOneEnqueuedWithTheRest_OnlyOnceItRuns()
        {
            var queue = new TranscriptionQueue();
            var changed = new List<string>();
            queue.Changed += changed.Add;

            queue.Enqueue("clip");
            Assert.Empty(changed);

            queue.TryStart("clip");
            queue.Complete("clip");
            Assert.Equal(["clip", "clip"], changed);

            // of one that was never running or asked for, nothing has changed
            queue.Complete("unknown");
            queue.Enqueue("other");
            queue.Complete("other");
            Assert.Equal(["clip", "clip"], changed);
        }

        [Fact]
        public void Changed_ThatThrows_DoesNotStopTheQueue()
        {
            var queue = new TranscriptionQueue();
            queue.Changed += _ => throw new InvalidOperationException("no one to tell");

            Assert.True(queue.Demand("clip"));
            Assert.True(queue.TryStart("clip", demanded: true));
            queue.Complete("clip", TranscriptOutcome.Transcribed);

            Assert.Equal(TranscriptionState.Idle, queue.State("clip"));
            Assert.Equal(TranscriptOutcome.Transcribed, queue.Outcome("clip"));
        }

        // ── The worker of the videos asked for ───────────────────────────────────

        private static async Task<bool> Until(Func<bool> met, int milliseconds = 2000)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();

            while (!met())
            {
                if (watch.ElapsedMilliseconds > milliseconds) return false;
                await Task.Delay(5);
            }

            return true;
        }

        [Fact]
        public async Task RunDemandedAsync_TranscribesWhatIsAskedFor_OneAtATime_AndKeepsWhatCameOfIt()
        {
            var queue = new TranscriptionQueue();
            var transcribed = new List<string>();
            int running = 0, most = 0;
            using var cancellation = new CancellationTokenSource();

            Task worker = TranscriptionService.RunDemandedAsync(queue, id =>
            {
                most = Math.Max(most, Interlocked.Increment(ref running));
                Assert.Equal(TranscriptionState.Running, queue.State(id));
                Thread.Sleep(20);
                lock (transcribed) transcribed.Add(id);
                Interlocked.Decrement(ref running);
                return (id == "silent") ? TranscriptOutcome.NoSpeech : TranscriptOutcome.Transcribed;
            }, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, cancellation.Token);

            queue.Demand("first");
            queue.Demand("silent");
            queue.Demand("third");

            Assert.True(await Until(() => queue.Outcome("third") is not null));
            Assert.Equal(["first", "silent", "third"], transcribed);
            Assert.Equal(1, most);
            Assert.Equal(TranscriptOutcome.Transcribed, queue.Outcome("first"));
            Assert.Equal(TranscriptOutcome.NoSpeech, queue.Outcome("silent"));
            Assert.Equal(TranscriptionState.Idle, queue.State("third"));

            cancellation.Cancel();
            await worker.WaitAsync(TimeSpan.FromSeconds(2));
        }

        [Fact]
        public async Task RunDemandedAsync_OfOneThatThrows_KeepsItAsFailed_AndGoesOn()
        {
            var queue = new TranscriptionQueue();
            using var cancellation = new CancellationTokenSource();

            Task worker = TranscriptionService.RunDemandedAsync(queue, id =>
            {
                if (id == "broken") throw new InvalidOperationException("no whisper");
                return TranscriptOutcome.Transcribed;
            }, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, cancellation.Token);

            queue.Demand("broken");
            queue.Demand("fine");

            Assert.True(await Until(() => queue.Outcome("fine") is not null));
            Assert.Equal(TranscriptOutcome.Failed, queue.Outcome("broken"));
            Assert.Equal(TranscriptOutcome.Transcribed, queue.Outcome("fine"));
            // and it's to be asked for again
            Assert.True(queue.Demand("broken"));

            cancellation.Cancel();
            await worker.WaitAsync(TimeSpan.FromSeconds(2));
        }

        [Fact]
        public async Task RunDemandedAsync_SkipsOneBeingTranscribedAlready_WithoutCompletingIt()
        {
            var queue = new TranscriptionQueue();
            var transcribed = new List<string>();
            using var cancellation = new CancellationTokenSource();

            // a worker of the rest is at it by the time it's asked for
            queue.Enqueue("busy");
            Assert.True(queue.TryStart("busy"));
            queue.Demand("busy");
            queue.Demand("next");

            Task worker = TranscriptionService.RunDemandedAsync(queue, id =>
            {
                lock (transcribed) transcribed.Add(id);
                return TranscriptOutcome.Transcribed;
            }, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, cancellation.Token);

            Assert.True(await Until(() => queue.Outcome("next") is not null));
            Assert.Equal(["next"], transcribed);
            Assert.Equal(TranscriptionState.Running, queue.State("busy"));

            queue.Complete("busy");
            Assert.Equal(TranscriptionState.Idle, queue.State("busy"));

            cancellation.Cancel();
            await worker.WaitAsync(TimeSpan.FromSeconds(2));
        }

        [Fact]
        public async Task RunDemandedAsync_Cancelled_EndsWithoutThrowing()
        {
            var queue = new TranscriptionQueue();
            using var cancellation = new CancellationTokenSource();

            Task worker = TranscriptionService.RunDemandedAsync(queue, _ => TranscriptOutcome.Transcribed, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, cancellation.Token);

            cancellation.Cancel();
            await worker.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.True(worker.IsCompletedSuccessfully);
        }

        // ── What's stored and what's told of a transcript ────────────────────────

        [Theory]
        [InlineData(TranscriptOutcome.Transcribed, null, true)]
        [InlineData(TranscriptOutcome.Transcribed, "[{}]", true)]
        [InlineData(TranscriptOutcome.NoSpeech, null, true)]
        [InlineData(TranscriptOutcome.NoSpeech, "", true)]
        [InlineData(TranscriptOutcome.NoAudio, null, true)]
        // a transcript there is isn't lost to one that found nothing or failed
        [InlineData(TranscriptOutcome.NoSpeech, "[{}]", false)]
        [InlineData(TranscriptOutcome.NoAudio, "[{}]", false)]
        [InlineData(TranscriptOutcome.Failed, "[{}]", false)]
        [InlineData(TranscriptOutcome.Failed, null, false)]
        public void ReplacesTranscript_KeepsATranscriptThatNothingBetterCameAfter(TranscriptOutcome outcome, string? stored, bool expected)
        {
            Assert.Equal(expected, VideoFile.ReplacesTranscript(outcome, stored));
        }

        // ── Segments whisper.cpp is stuck repeating ──────────────────────────────

        private static List<VideoFile.TranscriptSegment> Segments(params string[] texts)
        {
            return [.. texts.Select((text, index) => new VideoFile.TranscriptSegment(index * 1000, (index + 1) * 1000, text))];
        }

        [Fact]
        public void RemoveStuckSegments_OfATextInTwoCases_DoesNotThrow_AndCountsThemAsOne()
        {
            // [music] and [Music] of one film threw, and all of its transcript was lost
            var segments = Segments("Hello there.", "[music]", "How are you?", "[Music]", "Fine.", "[MUSIC]", "Good.", "[music]", "Bye.", "See you.");

            var kept = VideoFile.RemoveStuckSegments(segments, "film.mkv", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

            // four of ten, in whatever case, is one text stuck
            Assert.Equal(["Hello there.", "How are you?", "Fine.", "Good.", "Bye.", "See you."], kept.Select(segment => segment.Text));
        }

        [Fact]
        public void RemoveStuckSegments_KeepsATextThatComesAFewTimesAmongMany()
        {
            var texts = Enumerable.Range(0, 40).Select(index => $"Line {index}.").ToList();
            texts.InsertRange(10, ["[music]", "[Music]", "[music]", "[Music]"]);

            var kept = VideoFile.RemoveStuckSegments(Segments([.. texts]), "film.mkv", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

            Assert.Equal(44, kept.Count);
        }

        [Fact]
        public void RemoveStuckSegments_OfFewSegments_KeepsThemAll()
        {
            var kept = VideoFile.RemoveStuckSegments(Segments("Hi.", "hi.", "HI."), "clip.mp4", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

            Assert.Equal(3, kept.Count);
        }

        [Theory]
        // the kinds of the streams of a video as ffprobe lists them, when no audio came of it
        [InlineData("video\n", TranscriptOutcome.NoAudio)]
        [InlineData("video\nsubtitle\nattachment\n", TranscriptOutcome.NoAudio)]
        [InlineData("", TranscriptOutcome.NoAudio)]
        // it has audio, which FFmpeg failed to read, as out of time
        [InlineData("video\naudio\n", TranscriptOutcome.Failed)]
        [InlineData("video\r\nAUDIO\r\n", TranscriptOutcome.Failed)]
        [InlineData("video,\naudio,\n", TranscriptOutcome.Failed)]
        // its streams couldn't be listed either, as of a file that's gone
        [InlineData(null, TranscriptOutcome.Failed)]
        public void NoAudioOutcome_TellsAVideoOfNoAudioFromOneWhoseAudioCouldNotBeRead(string? streams, TranscriptOutcome expected)
        {
            Assert.Equal(expected, VideoFile.NoAudioOutcome(streams is null ? null : System.Text.Encoding.UTF8.GetBytes(streams)));
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("[]", false)]
        [InlineData("not json", false)]
        [InlineData("{}", false)]
        [InlineData("[{\"Index\":2,\"Language\":\"eng\",\"Codec\":\"subrip\"}]", true)]
        public void HasSubtitles_OfWhatIsStoredOfAVideo(string? subtitles, bool expected)
        {
            Assert.Equal(expected, Arcadeia.Controllers.LibraryController.HasSubtitles(subtitles));
        }

        [Fact]
        public void TranscriptStatusOf_AVideoNeverTranscribed()
        {
            var stored = new Models.MediaContainer { Id = "clip", Subtitles = "[]", Flags = [] };

            var status = Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Idle, null);

            Assert.Equal(new Models.TranscriptStatus(Available: true, State: "idle", Transcribed: false, Language: null, Outcome: null), status);
        }

        [Fact]
        public void TranscriptStatusOf_AVideoTranscribedAndAskedForAgain()
        {
            var stored = new Models.MediaContainer { Id = "clip", Transcript = "Hello", TranscriptLanguage = "en", TranscriptSegments = "[{}]", Flags = [] };

            var status = Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Running, null);

            Assert.Equal(new Models.TranscriptStatus(true, "running", true, "en", null), status);
        }

        [Theory]
        [InlineData(TranscriptOutcome.Transcribed, "transcribed")]
        [InlineData(TranscriptOutcome.NoSpeech, "noSpeech")]
        [InlineData(TranscriptOutcome.NoAudio, "noAudio")]
        [InlineData(TranscriptOutcome.Failed, "failed")]
        public void TranscriptStatusOf_NamesWhatCameOfIt(TranscriptOutcome outcome, string expected)
        {
            var stored = new Models.MediaContainer { Id = "clip", Flags = [] };

            Assert.Equal(expected, Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Queued, outcome).Outcome);
            Assert.Equal("queued", Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Queued, outcome).State);
        }

        [Fact]
        public void TranscriptStatusOf_AVideoOfSubtitlesOfItsOwn_IsNotToBeTranscribed()
        {
            // the language is that of its subtitles, which the search reads, and not of a transcript
            var stored = new Models.MediaContainer
            {
                Id = "film", Transcript = "Hello", TranscriptLanguage = "eng", Flags = [],
                Subtitles = "[{\"Index\":2,\"Language\":\"eng\",\"Codec\":\"subrip\"}]",
            };

            var status = Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Idle, null);

            Assert.Equal(new Models.TranscriptStatus(false, "idle", false, null, null), status);
        }

        [Fact]
        public void TranscriptStatusOf_TellsHowFarOneRunningIs_AndOfNoOther()
        {
            var stored = new Models.MediaContainer { Id = "clip", Flags = [] };

            Assert.Equal(35, Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Running, null, 35).Progress);
            Assert.Equal(0, Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Running, null, 0).Progress);
            // its audio is yet to be read
            Assert.Null(Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Running, null).Progress);
            Assert.Null(Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Queued, null, 35).Progress);
            Assert.Null(Arcadeia.Controllers.LibraryController.TranscriptStatusOf(stored, TranscriptionState.Idle, TranscriptOutcome.Transcribed, 100).Progress);
        }

        // ── Progress ─────────────────────────────────────────────────────────────

        [Fact]
        public void Progress_FollowsOneRunning_FromItsStartToItsEnd()
        {
            var queue = new TranscriptionQueue();

            queue.Demand("clip");

            // one waiting for its turn is nowhere yet, whatever is told of it
            queue.Report("clip", 50);
            Assert.Null(queue.Progress("clip"));

            Assert.True(queue.TryStart("clip", demanded: true));

            // nor is one whose audio is being read
            Assert.Null(queue.Progress("clip"));

            queue.Report("clip", 0);
            Assert.Equal(0, queue.Progress("clip"));

            queue.Report("clip", 35);
            Assert.Equal(35, queue.Progress("clip"));

            queue.Complete("clip", TranscriptOutcome.Transcribed);

            Assert.Null(queue.Progress("clip"));
        }

        [Fact]
        public void Progress_OfOneEnqueuedWithTheRest_IsToldTheSame()
        {
            var queue = new TranscriptionQueue();

            queue.Enqueue("clip");
            Assert.True(queue.TryStart("clip"));

            queue.Report("clip", 60);

            Assert.Equal(60, queue.Progress("clip"));

            queue.Complete("clip");

            Assert.Null(queue.Progress("clip"));
        }

        [Fact]
        public void Progress_ToldTooLate_IsNotKeptForTheNextTimeItIsTranscribed()
        {
            var queue = new TranscriptionQueue();

            queue.Demand("clip");
            queue.TryStart("clip", demanded: true);
            queue.Report("clip", 80);
            queue.Complete("clip", TranscriptOutcome.Failed);

            // a line of whisper.cpp read after it was stopped
            queue.Report("clip", 85);

            queue.Demand("clip");

            Assert.Null(queue.Progress("clip"));

            queue.TryStart("clip", demanded: true);

            Assert.Null(queue.Progress("clip"));
        }

        [Theory]
        [InlineData(-5, 0)]
        [InlineData(250, 100)]
        public void Progress_IsKeptWithinAHundredPercent(int told, int expected)
        {
            var queue = new TranscriptionQueue();

            queue.Demand("clip");
            queue.TryStart("clip", demanded: true);
            queue.Report("clip", told);

            Assert.Equal(expected, queue.Progress("clip"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Report_NoId_DoesNotThrow(string? id)
        {
            var queue = new TranscriptionQueue();

            queue.Report(id!, 10);

            Assert.Null(queue.Progress(id!));
        }

        [Fact]
        public void Changed_IsRaised_WhenOneRunningIsFurtherThanItWas_AndNotWhenItIsToldTheSameAgain()
        {
            var queue = new TranscriptionQueue();
            var raised = new List<string>();

            queue.Demand("clip");
            queue.TryStart("clip", demanded: true);

            queue.Changed += raised.Add;

            queue.Report("clip", 0);
            queue.Report("clip", 0);
            queue.Report("clip", 5);
            queue.Report("clip", 5);
            queue.Report("clip", 10);

            Assert.Equal(["clip", "clip", "clip"], raised);

            // nor of one that isn't running
            queue.Report("other", 10);

            Assert.Equal(3, raised.Count);
        }

        [Theory]
        [InlineData("whisper_print_progress_callback: progress =   5%", 5)]
        [InlineData("whisper_print_progress_callback: progress =  35%", 35)]
        [InlineData("whisper_print_progress_callback: progress = 100%", 100)]
        [InlineData("progress=7%", 7)]
        [InlineData("whisper_print_progress_callback: progress = 250%", 100)]
        [InlineData("whisper_full_with_state: progress callback set", null)]
        [InlineData("[00:00:00.000 --> 00:00:04.000]   We made 35% progress = good", null)]
        [InlineData("whisper_print_timings:     total time =  9034.12 ms", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void ParseTranscriptionProgress_ReadsHowFarWhisperSaysItIs(string? line, int? expected)
        {
            Assert.Equal(expected, VideoFile.ParseTranscriptionProgress(line));
        }

        [Fact]
        public void ProgressOf_TellsTheQueueOfTheServices_OfTheVideoOfTheId()
        {
            var queue = new TranscriptionQueue();
            var services = new ServiceCollection().AddSingleton<ITranscriptionQueue>(queue).BuildServiceProvider();

            queue.Demand("clip");
            queue.TryStart("clip", demanded: true);

            Action<int>? progress = VideoFile.ProgressOf(services, "clip");

            Assert.NotNull(progress);

            progress(45);

            Assert.Equal(45, queue.Progress("clip"));
        }

        [Fact]
        public void ProgressOf_NoQueueOrNoId_TellsNothing()
        {
            var queue = new TranscriptionQueue();
            var services = new ServiceCollection().AddSingleton<ITranscriptionQueue>(queue).BuildServiceProvider();

            Assert.Null(VideoFile.ProgressOf(services, null));
            Assert.Null(VideoFile.ProgressOf(services, ""));
            Assert.Null(VideoFile.ProgressOf(null, "clip"));
            Assert.Null(VideoFile.ProgressOf(new ServiceCollection().BuildServiceProvider(), "clip"));
        }

        [Fact]
        public async Task ReadLinesAsync_GivesEachLineAsItComes_AndReturnsThemAll()
        {
            var lines = new List<string>();

            string read = await VideoFile.ReadLinesAsync(new StringReader("one\ntwo\r\nthree"), lines.Add);

            Assert.Equal(["one", "two", "three"], lines);
            Assert.Equal("one\ntwo\nthree\n", read);
        }

        [Fact]
        public async Task ReadLinesAsync_IsReadToItsEnd_WhateverComesOfFollowingIt()
        {
            int given = 0;

            string read = await VideoFile.ReadLinesAsync(new StringReader("one\ntwo\nthree\n"), _ =>
            {
                given++;

                throw new InvalidOperationException("Nobody is listening.");
            });

            Assert.Equal(3, given);
            Assert.Equal("one\ntwo\nthree\n", read);
        }

        [Fact]
        public void FFmpeg_GivesWhatItWritesToItsStandardError_LineByLine_AndStillItsOutput()
        {
            if (OperatingSystem.IsWindows()) return;

            var lines = new List<string>();

            byte[]? output = VideoFile.FFmpeg("sh", ["-c", "\"echo out; echo 'progress =  40%' >&2; echo 'progress = 100%' >&2\""], 10000, true, null, default, lines.Add);

            Assert.Equal("out\n", System.Text.Encoding.UTF8.GetString(output!));
            Assert.Equal(["progress =  40%", "progress = 100%"], lines);
        }
    }
}
