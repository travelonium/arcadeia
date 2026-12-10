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

using System.Globalization;
using Xunit;
using Arcadeia.Configuration;

namespace Arcadeia.Tests
{
    public class SegmentArgumentsTests
    {
        private const string Path = "/media/videos/clip.mkv";

        private static FFmpegSettings Settings(string? hwaccel = null, string? ecv = null, string? eca = null, string? dcv = null, string? dca = null) => new()
        {
            TimeoutMilliseconds = 30000,
            HardwareAcceleration = hwaccel,
            Encoder = new FFmpegTranscoderSettings { Video = ecv, Audio = eca },
            Decoder = new FFmpegTranscoderSettings { Video = dcv, Audio = dca },
        };

        private static string[] Build(FFmpegSettings? settings = null, string quality = "", int sequence = 3, int duration = 10, int count = 1, double? length = 60.0) =>
            VideoFile.BuildSegmentArguments(Path, quality, sequence, duration, count, length, settings ?? Settings());

        private static int IndexOf(string[] arguments, string argument)
        {
            int index = Array.IndexOf(arguments, argument);
            Assert.True(index >= 0, $"'{argument}' is missing from: {string.Join(" ", arguments)}");
            return index;
        }

        private static int Input(string[] arguments) => IndexOf(arguments, $"-i \"{Path}\"");

        // ── Encoder ───────────────────────────────────────────────────────────────

        [Fact]
        public void DefaultEncoder_IsLibx264AtTheVeryfastPreset()
        {
            string[] arguments = Build();

            Assert.Contains("-c:v libx264", arguments);
            Assert.Contains("-preset veryfast", arguments);
            Assert.Contains("-pix_fmt yuv420p", arguments);
            Assert.Contains("-c:a aac", arguments);
        }

        [Theory]
        [InlineData("libx264")]
        [InlineData("LIBX264")]
        public void ConfiguredLibx264_IsAtTheVeryfastPreset(string encoder)
        {
            string[] arguments = Build(Settings(ecv: encoder));

            Assert.Contains($"-c:v {encoder}", arguments);
            Assert.Contains("-preset veryfast", arguments);
            Assert.Contains("-pix_fmt yuv420p", arguments);
        }

        [Theory]
        [InlineData("h264_videotoolbox")]
        [InlineData("h264_nvenc")]
        [InlineData("h264_vaapi")]
        [InlineData("h264_qsv")]
        public void HardwareEncoder_IsKeptWithoutAPreset(string encoder)
        {
            string[] arguments = Build(Settings(ecv: encoder));

            Assert.Contains($"-c:v {encoder}", arguments);
            Assert.DoesNotContain(arguments, x => x.StartsWith("-preset"));
            Assert.DoesNotContain(arguments, x => x.StartsWith("-pix_fmt"));
            Assert.DoesNotContain("-c:v libx264", arguments);
        }

        [Fact]
        public void ConfiguredAudioEncoder_ReplacesAac()
        {
            string[] arguments = Build(Settings(eca: "libopus"));

            Assert.Contains("-c:a libopus", arguments);
            Assert.DoesNotContain("-c:a aac", arguments);
        }

        // ── Hardware acceleration and decoders ────────────────────────────────────

        [Fact]
        public void HardwareAccelerationAndDecoders_ComeBeforeTheInput()
        {
            string[] arguments = Build(Settings(hwaccel: "videotoolbox", dcv: "hevc", dca: "ac3"));
            int input = Input(arguments);

            Assert.True(IndexOf(arguments, "-hwaccel videotoolbox") < input);
            Assert.True(IndexOf(arguments, "-c:v hevc") < input);
            Assert.True(IndexOf(arguments, "-c:a ac3") < input);
        }

        [Fact]
        public void NoHardwareAccelerationOrDecoders_AddsNothingForThem()
        {
            string[] arguments = Build();

            Assert.DoesNotContain(arguments, x => x.StartsWith("-hwaccel"));
            Assert.Equal(1, arguments.Count(x => x.StartsWith("-c:v")));
            Assert.Equal(1, arguments.Count(x => x.StartsWith("-c:a")));
            Assert.DoesNotContain(arguments, string.IsNullOrWhiteSpace);
        }

        // ── Timestamps ────────────────────────────────────────────────────────────

        [Fact]
        public void SeekDurationAndCopyts_ComeBeforeTheInput()
        {
            string[] arguments = Build(sequence: 3, duration: 10, count: 1);
            int input = Input(arguments);

            Assert.True(IndexOf(arguments, "-ss 30") < input);
            Assert.True(IndexOf(arguments, "-t 10") < input);
            Assert.True(IndexOf(arguments, "-copyts") < input);
        }

        [Fact]
        public void CountOfSegments_SetsTheDuration()
        {
            Assert.Contains("-t 30", Build(sequence: 0, duration: 10, count: 3));
        }

        [Fact]
        public void CountOfZero_TranscodesTheRestOfTheVideo()
        {
            Assert.Contains("-t 22.5", Build(sequence: 2, duration: 10, count: 0, length: 42.5));
        }

        [Fact]
        public void CountOfZeroWithoutALength_LeavesTheDurationOut()
        {
            Assert.DoesNotContain(Build(count: 0, length: null), x => x.StartsWith("-t"));
        }

        [Fact]
        public void Numbers_IgnoreTheCurrentCulture()
        {
            CultureInfo culture = CultureInfo.CurrentCulture;

            try
            {
                // Writes 22,5 for 22.5, which FFmpeg wouldn't take. Built from the invariant culture
                // so it works where the tests run with invariant globalization too.
                CultureInfo comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                comma.NumberFormat.NumberDecimalSeparator = ",";
                CultureInfo.CurrentCulture = comma;

                Assert.Contains("-t 22.5", Build(sequence: 2, duration: 10, count: 0, length: 42.5));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        // ── Streams ───────────────────────────────────────────────────────────────

        [Fact]
        public void OnlyTheFirstVideoAndAudioStreams_AreMapped()
        {
            string[] arguments = Build();
            int input = Input(arguments);

            Assert.True(IndexOf(arguments, "-map 0:V:0") > input);
            Assert.True(IndexOf(arguments, "-map 0:a:0?") > input);
            Assert.Equal(2, arguments.Count(x => x.StartsWith("-map")));
            Assert.DoesNotContain("-map 0", arguments);
            Assert.DoesNotContain("-map -0:s", arguments);
        }

        // ── Output ────────────────────────────────────────────────────────────────

        [Fact]
        public void Output_IsMpegtsPipedToTheStandardOutput()
        {
            string[] arguments = Build();

            Assert.Equal("pipe:1", arguments[^1]);
            Assert.Equal("-f mpegts", arguments[^2]);
            Assert.DoesNotContain(arguments, x => x.Contains("segment"));
            Assert.DoesNotContain(arguments, x => x.Contains(".ts"));
        }

        [Fact]
        public void PixelFormat_ComesAfterTheInputAndBeforeTheOutput()
        {
            string[] arguments = Build(quality: "720p");

            Assert.True(IndexOf(arguments, "-pix_fmt yuv420p") > Input(arguments));
            Assert.True(IndexOf(arguments, "-pix_fmt yuv420p") < IndexOf(arguments, "pipe:1"));
        }

        [Theory]
        [InlineData("240p", "-vf scale=-2:240 -b:v 700k -maxrate 700k -bufsize 1400k -b:a 128k")]
        [InlineData("720", "-vf scale=-2:720 -b:v 4000k -maxrate 4000k -bufsize 8000k -b:a 128k")]
        [InlineData("4K", "-vf scale=-2:2160 -b:v 45000k -maxrate 45000k -bufsize 90000k -b:a 128k")]
        public void Quality_ScalesBeforeTheOutput(string quality, string expected)
        {
            string[] arguments = Build(quality: quality);

            // Trailing options after the output are ignored by FFmpeg
            Assert.True(IndexOf(arguments, expected) < IndexOf(arguments, "pipe:1"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("original")]
        [InlineData("master")]
        public void OtherQuality_DoesNotScale(string quality)
        {
            string[] arguments = Build(quality: quality);

            Assert.DoesNotContain(arguments, x => x.StartsWith("-vf") || x.Contains("-b:v"));
        }

        // ── Last segment ──────────────────────────────────────────────────────────

        [Fact]
        public void Durations_AreTheSegmentDurationAndTheRest()
        {
            Assert.Equal([10.0, 10.0, 5.0], VideoFile.SegmentDurations(25.0, 10));
            Assert.Equal([10.0, 10.0], VideoFile.SegmentDurations(20.0, 10));
        }

        [Fact]
        public void Durations_AddATooShortRestToTheSegmentBefore()
        {
            // 60.006 s used to list a 6 ms segment without a single frame
            List<double> durations = VideoFile.SegmentDurations(60.006, 10);

            Assert.Equal(6, durations.Count);
            Assert.Equal(10.006, durations[^1], 6);
            Assert.Equal(60.006, durations.Sum(), 6);
        }

        [Fact]
        public void Durations_KeepARestOfHalfASecond()
        {
            Assert.Equal([10.0, 0.5], VideoFile.SegmentDurations(10.5, 10));
        }

        [Fact]
        public void Durations_KeepAVideoShorterThanTheMinimum()
        {
            Assert.Equal([0.2], VideoFile.SegmentDurations(0.2, 10));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(0.0)]
        public void Durations_OfAnUnknownOrEmptyVideo_AreNone(double? length)
        {
            Assert.Empty(VideoFile.SegmentDurations(length, 10));
        }

        [Fact]
        public void LastSegment_AlsoTranscodesATooShortRest()
        {
            string[] arguments = Build(sequence: 5, duration: 10, count: 1, length: 60.006);

            Assert.Contains("-ss 50", arguments);
            Assert.Contains(arguments, x => x.StartsWith("-t 10.006"));
        }

        [Fact]
        public void OtherSegments_KeepTheirDuration()
        {
            Assert.Contains("-t 10", Build(sequence: 4, duration: 10, count: 1, length: 60.006));
            Assert.Contains("-t 10", Build(sequence: 5, duration: 10, count: 1, length: 60.5));
            Assert.Contains("-t 10", Build(sequence: 9, duration: 10, count: 1, length: 60.006));
        }

        // ── Timeout ───────────────────────────────────────────────────────────────

        [Fact]
        public void Timeout_IsTheConfiguredOneForAShort1080pSegment()
        {
            Assert.Equal(60000, VideoFile.SegmentTimeout(60000, 10, new ResolutionType(1920, 1080)));
        }

        [Fact]
        public void Timeout_ScalesWithTheDuration()
        {
            Assert.Equal(40000, VideoFile.SegmentTimeout(30000, 10, new ResolutionType(1920, 1080)));
            Assert.Equal(80000, VideoFile.SegmentTimeout(30000, 20, new ResolutionType(1920, 1080)));
        }

        [Fact]
        public void Timeout_ScalesWithTheResolutionAbove1080p()
        {
            Assert.Equal(160000, VideoFile.SegmentTimeout(30000, 10, new ResolutionType(3840, 2160)));
        }

        [Fact]
        public void Timeout_IsNotShortenedForSmallerVideos()
        {
            Assert.Equal(40000, VideoFile.SegmentTimeout(30000, 10, new ResolutionType(640, 360)));
        }

        [Fact]
        public void Timeout_WithAnUnknownResolutionOrDuration_IsAtLeastTheConfiguredOne()
        {
            Assert.Equal(40000, VideoFile.SegmentTimeout(30000, 10, new ResolutionType(null, null)));
            Assert.Equal(30000, VideoFile.SegmentTimeout(30000, -5, new ResolutionType(1920, 1080)));
        }

        [Fact]
        public void Timeout_DoesNotOverflow()
        {
            Assert.Equal(int.MaxValue, VideoFile.SegmentTimeout(30000, 1e9, new ResolutionType(7680, 4320)));
        }
    }
}
