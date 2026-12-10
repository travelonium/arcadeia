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

using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Arcadeia.Tests
{
    public class EmbeddedSubtitleTests
    {
        private const string Video = "/media/videos/film.mkv";

        // ── Timeout ───────────────────────────────────────────────────────────

        [Fact]
        public void SubtitleTimeout_SmallVideo_IsTheConfiguredOne()
        {
            Assert.Equal(30000, VideoFile.SubtitleTimeout(200_000_000, 30000));
        }

        [Fact]
        public void SubtitleTimeout_LargeVideo_IsAsLongAsReadingItTakes()
        {
            // 3.9 GB at 20 MB/s
            Assert.Equal(196000, VideoFile.SubtitleTimeout(3_900_000_000, 30000));
        }

        [Fact]
        public void SubtitleTimeout_LongerConfiguredOne_IsKept()
        {
            Assert.Equal(600000, VideoFile.SubtitleTimeout(3_900_000_000, 600000));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void SubtitleTimeout_UnknownSize_IsTheConfiguredOne(long bytes)
        {
            Assert.Equal(30000, VideoFile.SubtitleTimeout(bytes, 30000));
        }

        [Fact]
        public void SubtitleTimeout_HugeVideo_DoesNotOverflow()
        {
            Assert.Equal(int.MaxValue, VideoFile.SubtitleTimeout(long.MaxValue, 30000));
        }

        // ── Probe ─────────────────────────────────────────────────────────────

        private static List<Models.SubtitleTrack> Parse(string json) => VideoFile.ParseSubtitleTracks(Encoding.UTF8.GetBytes(json));

        [Fact]
        public void ParseSubtitleTracks_TellsTheIndexLanguageTitleAndFlagsOfEach()
        {
            var tracks = Parse("""
                {"streams":[
                    {"index":2,"codec_name":"subrip","disposition":{"default":1,"forced":0},"tags":{"language":"eng","title":"English"}},
                    {"index":3,"codec_name":"subrip","disposition":{"default":0,"forced":0},"tags":{"language":"eng","title":"English [SDH]"}},
                    {"index":7,"codec_name":"ass","disposition":{"default":0,"forced":1},"tags":{"language":"swe"}}
                ]}
                """);

            Assert.Equal(
            [
                new Models.SubtitleTrack(2, "eng", "English", "subrip", true, false),
                new Models.SubtitleTrack(3, "eng", "English [SDH]", "subrip", false, false),
                new Models.SubtitleTrack(7, "swe", null, "ass", false, true),
            ], tracks);
        }

        [Fact]
        public void ParseSubtitleTracks_LeavesOutTheOnesThatArePictures()
        {
            var tracks = Parse("""
                {"streams":[
                    {"index":2,"codec_name":"hdmv_pgs_subtitle","tags":{"language":"eng"}},
                    {"index":3,"codec_name":"dvd_subtitle"},
                    {"index":4,"codec_name":"mov_text","tags":{"language":"eng"}}
                ]}
                """);

            Assert.Equal([4], tracks.Select(track => track.Index));
        }

        [Fact]
        public void ParseSubtitleTracks_ReadsTagsOfAnyCaseAndTakesABlankTitleForNone()
        {
            var tracks = Parse("""
                {"streams":[
                    {"index":2,"codec_name":"subrip","tags":{"LANGUAGE":"fra","TITLE":"  Français  "}},
                    {"index":3,"codec_name":"subrip","tags":{"language":"deu","title":"   "}},
                    {"index":4,"codec_name":"subrip"}
                ]}
                """);

            Assert.Equal(
            [
                new Models.SubtitleTrack(2, "fra", "Français", "subrip", false, false),
                new Models.SubtitleTrack(3, "deu", null, "subrip", false, false),
                new Models.SubtitleTrack(4, null, null, "subrip", false, false),
            ], tracks);
        }

        [Fact]
        public void ParseSubtitleTracks_LeavesOutTheOnesFFmpegCantRead()
        {
            var tracks = Parse("""
                {"streams":[
                    {"index":2,"codec_name":"ttml","tags":{"language":"eng"}},
                    {"index":3,"codec_name":"subrip","tags":{"language":"eng"}}
                ]}
                """);

            Assert.Equal([3], tracks.Select(track => track.Index));
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("""{"streams":[]}""")]
        public void ParseSubtitleTracks_NoStreams_IsEmpty(string json)
        {
            Assert.Empty(Parse(json));
        }

        // ── Arguments ─────────────────────────────────────────────────────────

        [Fact]
        public void BuildSubtitleArguments_WritesTheOneAskedForToTheOutputAndTheOthersToFiles()
        {
            string folder = System.IO.Path.Combine("/tmp", "subtitles");
            string[] arguments = VideoFile.BuildSubtitleArguments(Video, 3, [2, 3, 4], folder);

            Assert.Equal(
            [
                "-y",
                $"-i \"{Video}\"",
                $"-map 0:2 -c:s webvtt -f webvtt \"{System.IO.Path.Combine(folder, "2.vtt")}\"",
                $"-map 0:4 -c:s webvtt -f webvtt \"{System.IO.Path.Combine(folder, "4.vtt")}\"",
                "-map 0:3 -c:s webvtt -f webvtt -",
            ], arguments);
        }

        [Fact]
        public void BuildSubtitleArguments_OneAlone_WritesNoFile()
        {
            Assert.Equal(["-y", $"-i \"{Video}\"", "-map 0:5 -c:s webvtt -f webvtt -"], VideoFile.BuildSubtitleArguments(Video, 5, [], ""));
        }

        [Fact]
        public void BuildSubtitleArguments_AnIndexTwice_IsWrittenOnce()
        {
            string[] arguments = VideoFile.BuildSubtitleArguments(Video, 2, [3, 3, 2], "/tmp/subtitles");

            Assert.Single(arguments, argument => argument.StartsWith("-map 0:3 ", StringComparison.Ordinal));
            Assert.Single(arguments, argument => argument.StartsWith("-map 0:2 ", StringComparison.Ordinal));
        }

        // ── Extraction ────────────────────────────────────────────────────────

        private static byte[] Vtt(int index) => Encoding.UTF8.GetBytes($"WEBVTT\n\n00:00.000 --> 00:01.000\nstream {index}\n");

        /// <summary>
        /// The files ffmpeg is told to write by the arguments, by the index of their stream.
        /// </summary>
        private static Dictionary<int, string> Files(string[] arguments)
        {
            return arguments
                .Select(argument => Regex.Match(argument, "^-map 0:(\\d+) .* \"(.+)\"$"))
                .Where(match => match.Success)
                .ToDictionary(match => int.Parse(match.Groups[1].Value), match => match.Groups[2].Value);
        }

        [Fact]
        public void ExtractSubtitles_ExtractsAllOfThemInOneRead()
        {
            List<string[]> runs = [];
            string? folder = null;

            var subtitles = VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 60000, arguments =>
            {
                runs.Add(arguments);

                foreach (var file in Files(arguments))
                {
                    folder = System.IO.Path.GetDirectoryName(file.Value);
                    File.WriteAllBytes(file.Value, Vtt(file.Key));
                }

                return Vtt(3);
            });

            Assert.Single(runs);
            Assert.Equal([2, 3, 4], subtitles.Keys.Order());
            Assert.All(subtitles, subtitle => Assert.Equal(Vtt(subtitle.Key), subtitle.Value));
            Assert.NotNull(folder);
            Assert.False(Directory.Exists(folder));
        }

        [Fact]
        public void ExtractSubtitles_AStreamWithoutAFile_IsLeftOut()
        {
            var subtitles = VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 60000, arguments =>
            {
                var files = Files(arguments);

                File.WriteAllBytes(files[2], Vtt(2));
                File.WriteAllBytes(files[4], []);

                return Vtt(3);
            });

            Assert.Equal([2, 3], subtitles.Keys.Order());
        }

        [Fact]
        public void ExtractSubtitles_TheReadOfAllFails_ExtractsTheOneAskedForAloneAndKeepsNoneOfWhatWasLeft()
        {
            List<string[]> runs = [];
            string? folder = null;

            var subtitles = VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 60000, arguments =>
            {
                runs.Add(arguments);

                if (runs.Count > 1) return Vtt(3);

                // Cut short where it failed, as ffmpeg leaves it
                foreach (var file in Files(arguments))
                {
                    folder = System.IO.Path.GetDirectoryName(file.Value);
                    File.WriteAllBytes(file.Value, Vtt(file.Key));
                }

                return null;
            });

            Assert.Equal(2, runs.Count);
            Assert.Equal(VideoFile.BuildSubtitleArguments(Video, 3, [], ""), runs[1]);
            Assert.Equal([3], subtitles.Keys);
            Assert.Equal(Vtt(3), subtitles[3]);
            Assert.NotNull(folder);
            Assert.False(Directory.Exists(folder));
        }

        [Fact]
        public void ExtractSubtitles_TellsToReadThemApart_WhenTheReadOfAllFailsAndThatOfTheOneDoesnt()
        {
            int runs = 0;

            VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 60000, _ => (++runs > 1) ? Vtt(3) : null, out bool apart);

            Assert.True(apart);
        }

        [Fact]
        public void ExtractSubtitles_DoesntTellToReadThemApart_WhenTheyreAllRead()
        {
            VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 60000, Extract, out bool apart);

            Assert.False(apart);
        }

        [Fact]
        public void ExtractSubtitles_DoesntTellToReadThemApart_WhenTheOneFailsToo()
        {
            // As when the disk of the video is gone for a moment, which tells nothing of its subtitles
            VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 60000, _ => null, out bool apart);

            Assert.False(apart);
        }

        [Fact]
        public void ExtractSubtitles_DoesntTellToReadThemApart_WhenTheTimeRanOut()
        {
            VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 0, _ => null, out bool apart);

            Assert.False(apart);
        }

        [Fact]
        public void ExtractSubtitles_DoesntTellToReadThemApart_WhenItsTheOnlyOne()
        {
            VideoFile.ExtractSubtitles(Video, 3, [3], 60000, _ => Vtt(3), out bool apart);

            Assert.False(apart);
        }

        [Fact]
        public void ExtractSubtitles_TheTimeRanOut_IsNotTriedAgain()
        {
            int runs = 0;

            var subtitles = VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 0, _ =>
            {
                runs++;

                return null;
            });

            Assert.Equal(1, runs);
            Assert.Empty(subtitles);
        }

        [Fact]
        public void ExtractSubtitles_NoneCanBeExtracted_IsEmpty()
        {
            int runs = 0;

            var subtitles = VideoFile.ExtractSubtitles(Video, 3, [2, 3, 4], 60000, _ =>
            {
                runs++;

                return null;
            });

            Assert.Equal(2, runs);
            Assert.Empty(subtitles);
        }

        [Theory]
        [InlineData(new int[0])]
        [InlineData(new[] { 3 })]
        public void ExtractSubtitles_NoOtherStream_ExtractsTheOneAlone(int[] indexes)
        {
            List<string[]> runs = [];

            var subtitles = VideoFile.ExtractSubtitles(Video, 3, indexes, 60000, arguments =>
            {
                runs.Add(arguments);

                return Vtt(3);
            });

            Assert.Equal([VideoFile.BuildSubtitleArguments(Video, 3, [], "")], runs);
            Assert.Equal([3], subtitles.Keys);
        }

        // ── Reading ───────────────────────────────────────────────────────────

        private static readonly List<Models.SubtitleTrack> Tracks =
        [
            new(2, "eng", "English", "subrip", true, false),
            new(3, "eng", "English [SDH]", "subrip", false, false),
            new(4, "swe", null, "subrip", false, false),
        ];

        /// <summary>
        /// A video of a file of its own, which what's read of it is kept by, removed with the test.
        /// </summary>
        private sealed class Film : IDisposable
        {
            public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "arcadeia-film-" + Guid.NewGuid().ToString("N") + ".mkv");

            public Film() => File.WriteAllBytes(Path, new byte[16]);

            public void Dispose() => File.Delete(Path);
        }

        /// <summary>
        /// What ffmpeg does of the arguments, without it: every file written, and the one asked for returned.
        /// </summary>
        private static byte[]? Extract(string[] arguments)
        {
            foreach (var file in Files(arguments)) File.WriteAllBytes(file.Value, Vtt(file.Key));

            return Vtt(int.Parse(Regex.Match(arguments[^1], "^-map 0:(\\d+) ").Groups[1].Value));
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_ReadsTheVideoOnceForAllItsSubtitles()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            int probes = 0, runs = 0;

            Task<byte[]?> Read(int index) => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, index, 30000, cache, () => { probes++; return Tracks; }, (arguments, _) => { runs++; return Extract(arguments); });

            Assert.Equal(Vtt(3), await Read(3));
            Assert.Equal(Vtt(2), await Read(2));
            Assert.Equal(Vtt(4), await Read(4));
            Assert.Equal(Vtt(3), await Read(3));
            Assert.Equal(1, probes);
            Assert.Equal(1, runs);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_TwoAtOnce_ReadTheVideoOnce()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            using ManualResetEventSlim started = new(), finish = new();
            int runs = 0;

            Task<byte[]?> Read(int index) => Task.Run(() => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, index, 30000, cache, () => Tracks, (arguments, _) =>
            {
                Interlocked.Increment(ref runs);
                started.Set();
                finish.Wait(TimeSpan.FromSeconds(30));

                return Extract(arguments);
            }));

            Task<byte[]?> first = Read(2);

            Assert.True(started.Wait(TimeSpan.FromSeconds(30)));

            Task<byte[]?> second = Read(3);

            // For the second to have come to wait for the first, which it's to find done
            await Task.Delay(200);

            Assert.False(second.IsCompleted);

            finish.Set();

            Assert.Equal(Vtt(2), await first);
            Assert.Equal(Vtt(3), await second);
            Assert.Equal(1, runs);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_GivenUpWhileWaiting_IsNothingAndLeavesTheReadBe()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            using ManualResetEventSlim started = new(), finish = new();
            using CancellationTokenSource given = new();
            int runs = 0;

            byte[]? Run(string[] arguments, int timeout)
            {
                Interlocked.Increment(ref runs);
                started.Set();
                finish.Wait(TimeSpan.FromSeconds(30));

                return Extract(arguments);
            }

            Task<byte[]?> first = Task.Run(() => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, 2, 30000, cache, () => Tracks, Run));

            Assert.True(started.Wait(TimeSpan.FromSeconds(30)));

            Task<byte[]?> second = Task.Run(() => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, 3, 30000, cache, () => Tracks, Run, given.Token));

            await Task.Delay(200);
            given.Cancel();

            Assert.Null(await second);

            finish.Set();

            Assert.Equal(Vtt(2), await first);

            // Extracted by the read it gave up waiting for
            Assert.Equal(Vtt(3), await VideoFile.ReadEmbeddedSubtitleAsync(film.Path, 3, 30000, cache, () => Tracks, Run));
            Assert.Equal(1, runs);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_OneOfThemCantBeConverted_ReadsEachAloneOnceThatsKnown()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            List<int> outputs = [];

            // FFmpeg gives all of them up when it's to convert the one of index 4 among them
            Task<byte[]?> Read(int index) => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, index, 30000, cache, () => Tracks, (arguments, _) =>
            {
                outputs.Add(arguments.Count(argument => argument.StartsWith("-map ", StringComparison.Ordinal)));

                return (outputs[^1] > 1) ? null : Extract(arguments);
            });

            Assert.Equal(Vtt(2), await Read(2));

            // All three together, which fails, then the one alone
            Assert.Equal([3, 1], outputs);

            Assert.Equal(Vtt(3), await Read(3));

            // The next one alone at once, without the read of all that fails
            Assert.Equal([3, 1, 1], outputs);

            // And the first one of what was kept
            Assert.Equal(Vtt(2), await Read(2));
            Assert.Equal([3, 1, 1], outputs);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_AReadThatFailsAltogether_IsTriedTogetherAgain()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            List<int> outputs = [];
            bool failing = true;

            Task<byte[]?> Read(int index) => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, index, 30000, cache, () => Tracks, (arguments, _) =>
            {
                outputs.Add(arguments.Count(argument => argument.StartsWith("-map ", StringComparison.Ordinal)));

                return failing ? null : Extract(arguments);
            });

            Assert.Null(await Read(2));

            failing = false;

            Assert.Equal(Vtt(2), await Read(2));
            Assert.Equal(Vtt(3), await Read(3));
            Assert.Equal([3, 1, 3], outputs);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_NotASubtitleOfTheVideo_IsNothingWithoutAReadOfIt()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            int runs = 0;

            Assert.Null(await VideoFile.ReadEmbeddedSubtitleAsync(film.Path, 0, 30000, cache, () => Tracks, (arguments, _) => { runs++; return Extract(arguments); }));
            Assert.Equal(0, runs);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_TheVideoChanged_IsReadAgain()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            int runs = 0;

            Task<byte[]?> Read() => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, 2, 30000, cache, () => Tracks, (arguments, _) => { runs++; return Extract(arguments); });

            await Read();
            File.WriteAllBytes(film.Path, new byte[32]);
            await Read();

            Assert.Equal(2, runs);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_AReadThatFails_IsNothingAndIsTriedAgainWhenAskedAgain()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            bool failing = true;

            Task<byte[]?> Read() => VideoFile.ReadEmbeddedSubtitleAsync(film.Path, 2, 30000, cache, () => Tracks, (arguments, _) => failing ? null : Extract(arguments));

            Assert.Null(await Read());

            failing = false;

            Assert.Equal(Vtt(2), await Read());
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_ALargeVideo_IsGivenLongerThanTheConfiguredTimeout()
        {
            using Film film = new();
            var cache = new VideoFile.SubtitleCache(1024 * 1024);
            int given = 0;

            await VideoFile.ReadEmbeddedSubtitleAsync(film.Path, 2, 500, cache, () => Tracks, (arguments, timeout) => { given = timeout; return Extract(arguments); });

            // 16 bytes are read in less than a second, which is longer than the 500 ms configured
            Assert.Equal(1000, given);
        }

        [Fact]
        public async Task ReadEmbeddedSubtitle_NoSuchVideo_IsNothing()
        {
            Assert.Null(await VideoFile.ReadEmbeddedSubtitleAsync(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".mkv"), 2, "ffmpeg", "ffprobe", 30000));
        }

        // ── Cache ─────────────────────────────────────────────────────────────

        [Fact]
        public void SubtitleCache_KeepsWhatItIsGiven()
        {
            var cache = new VideoFile.SubtitleCache(100);

            cache.Set("a", new byte[40]);

            Assert.True(cache.TryGet("a", out byte[] subtitle));
            Assert.Equal(40, subtitle.Length);
            Assert.False(cache.TryGet("b", out _));
            Assert.Equal(40, cache.Bytes);
            Assert.Equal(1, cache.Count);
        }

        [Fact]
        public void SubtitleCache_Full_DropsTheLeastLatelyUsed()
        {
            var cache = new VideoFile.SubtitleCache(100);

            cache.Set("a", new byte[40]);
            cache.Set("b", new byte[40]);

            // a is now used later than b
            Assert.True(cache.TryGet("a", out _));

            cache.Set("c", new byte[40]);

            Assert.True(cache.TryGet("a", out _));
            Assert.False(cache.TryGet("b", out _));
            Assert.True(cache.TryGet("c", out _));
            Assert.Equal(80, cache.Bytes);
        }

        [Fact]
        public void SubtitleCache_SetAgain_ReplacesWhatItHad()
        {
            var cache = new VideoFile.SubtitleCache(100);

            cache.Set("a", new byte[40]);
            cache.Set("a", new byte[60]);

            Assert.True(cache.TryGet("a", out byte[] subtitle));
            Assert.Equal(60, subtitle.Length);
            Assert.Equal(60, cache.Bytes);
            Assert.Equal(1, cache.Count);
        }

        [Fact]
        public void SubtitleCache_OneLargerThanAllItHolds_IsNotKeptAndDropsNoOther()
        {
            var cache = new VideoFile.SubtitleCache(100);

            cache.Set("a", new byte[40]);
            cache.Set("b", new byte[101]);

            Assert.True(cache.TryGet("a", out _));
            Assert.False(cache.TryGet("b", out _));
            Assert.Equal(40, cache.Bytes);
        }
    }
}
