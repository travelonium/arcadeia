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
using System.Diagnostics;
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

        private static string[] Build(FFmpegSettings? settings = null, string quality = "", int sequence = 3, int duration = 10, int count = 1, double? length = 60.0, ResolutionType? source = null) =>
            VideoFile.BuildSegmentArguments(Path, quality, sequence, duration, count, length, settings ?? Settings(), source);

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
        [InlineData("240p", "-vf scale=-2:240 -b:v 700k -maxrate 700k -bufsize 1400k")]
        [InlineData("720", "-vf scale=-2:720 -b:v 4000k -maxrate 4000k -bufsize 8000k")]
        [InlineData("4K", "-vf scale=-2:2160 -b:v 18000k -maxrate 18000k -bufsize 36000k")]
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

        // ── Qualities ───────────────────────────────────────────────────────────

        [Theory]
        [InlineData(3840, 2160, 2160, 3840, 2160)]
        [InlineData(3840, 2160, 1080, 1920, 1080)]
        [InlineData(3840, 2160, 480, 854, 480)]
        [InlineData(1920, 800, 1080, 1920, 800)]   // wide, fits the 1080 frame whole
        [InlineData(1920, 800, 720, 1280, 534)]
        [InlineData(3840, 1600, 1080, 1920, 800)]
        [InlineData(1080, 1920, 1080, 1080, 1920)] // portrait, fits the upright 1080 frame whole
        [InlineData(1080, 1920, 720, 720, 1280)]
        [InlineData(1440, 1080, 720, 960, 720)]    // 4:3
        [InlineData(640, 360, 1080, 640, 360)]     // never larger than the video
        [InlineData(853, 480, 480, 852, 480)]      // odd sides made even
        public void QualitySize_FitsTheVideoInTheFrameOfTheQuality(long width, long height, int quality, long expectedWidth, long expectedHeight)
        {
            Assert.Equal((expectedWidth, expectedHeight), VideoFile.QualitySize(new ResolutionType(width, height), quality));
        }

        [Fact]
        public void QualitySize_OfAnUnknownSize_IsNull()
        {
            Assert.Null(VideoFile.QualitySize(new ResolutionType(null, null), 1080));
            Assert.Null(VideoFile.QualitySize(new ResolutionType(0, 0), 1080));
        }

        [Fact]
        public void Quality_ScalesToTheFittedSizeOfTheVideo()
        {
            string[] arguments = Build(quality: "720", source: new ResolutionType(1920, 800));

            Assert.Contains(arguments, x => x.StartsWith("-vf scale=1280:534 "));
        }

        private static List<string> Variants(string playlist) =>
            playlist.Split('\n').Where(x => x.EndsWith(".m3u8")).ToList();

        [Fact]
        public void MasterPlaylist_Of4K_HasEveryQuality()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(3840, 2160));

            Assert.Equal(["2160.m3u8", "1080.m3u8", "720.m3u8", "480.m3u8", "360.m3u8", "240.m3u8"], Variants(playlist));
            Assert.Contains("BANDWIDTH=18000000,RESOLUTION=3840x2160,", playlist);
            Assert.StartsWith("#EXTM3U", playlist);
        }

        [Fact]
        public void MasterPlaylist_OfAWideVideo_HasTheQualityItFitsInWhole()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(1920, 800));

            Assert.Equal(["1080.m3u8", "720.m3u8", "480.m3u8", "360.m3u8", "240.m3u8"], Variants(playlist));
            Assert.Contains("RESOLUTION=1920x800,", playlist);
            Assert.Contains("RESOLUTION=1280x534,", playlist);
        }

        [Fact]
        public void MasterPlaylist_OfABetweenSize_HasTheQualityAboveItAtItsOwnSize()
        {
            // 2560x1440 is larger than 1080 and fits 2160 whole, at its own size
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(2560, 1440));

            Assert.Equal("2160.m3u8", Variants(playlist)[0]);
            Assert.Contains("RESOLUTION=2560x1440,", playlist);
        }

        [Fact]
        public void MasterPlaylist_OfAPortraitVideo_IsUpright()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(1080, 1920));

            Assert.Equal("1080.m3u8", Variants(playlist)[0]);
            Assert.Contains("RESOLUTION=1080x1920,", playlist);
        }

        [Fact]
        public void MasterPlaylist_OfATinyVideo_HasTheLowestQualityAtItsOwnSize()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(160, 120));

            Assert.Equal(["240.m3u8"], Variants(playlist));
            Assert.Contains("RESOLUTION=160x120,", playlist);
        }

        [Fact]
        public void MasterPlaylist_OfAnOddSize_StopsAtTheQualityItFitsInWhole()
        {
            // 853 is made 852, which isn't the size of the video but fits it in 480 all the same
            Assert.Equal(["480.m3u8", "360.m3u8", "240.m3u8"], Variants(VideoFile.BuildMasterPlaylist(new ResolutionType(853, 480))));
        }

        [Fact]
        public void MasterPlaylist_OfAnUnknownSize_HasTheOriginalQuality()
        {
            Assert.Equal(["original.m3u8"], Variants(VideoFile.BuildMasterPlaylist(new ResolutionType(null, null))));
        }

        [Fact]
        public void MasterPlaylist_IgnoresTheCurrentCulture()
        {
            CultureInfo culture = CultureInfo.CurrentCulture;

            try
            {
                CultureInfo spaced = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                spaced.NumberFormat.NumberGroupSeparator = " ";
                CultureInfo.CurrentCulture = spaced;

                Assert.Contains("BANDWIDTH=18000000,", VideoFile.BuildMasterPlaylist(new ResolutionType(3840, 2160)));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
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
        public void Durations_OfAnInflatedLength_AreCapped()
        {
            // 5,000,000 s over 10 s segments is 500,000 entries; the cap bounds the list and the
            // playlist string built from it, so a declared or probed duration can't exhaust memory.
            Assert.Equal(VideoFile.MaximumSegments, VideoFile.SegmentDurations(5_000_000.0, 10).Count);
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

        // ── Audio layout ──────────────────────────────────────────────────────────

        [Fact]
        public void TranscodedAudio_IsInALayoutBrowsersDecode()
        {
            string[] arguments = Build();

            Assert.Contains($"-af {VideoFile.AudioLayout}", arguments);
            Assert.True(Input(arguments) < IndexOf(arguments, $"-af {VideoFile.AudioLayout}"));
            Assert.Equal("aformat=channel_layouts=5.1|stereo|mono", VideoFile.AudioLayout);
        }

        // ── Streams ───────────────────────────────────────────────────────────────

        private const string Probe = """
            {
              "streams": [
                { "codec_type": "video", "codec_name": "mjpeg", "pix_fmt": "yuvj420p", "disposition": { "attached_pic": 1 } },
                { "codec_type": "video", "codec_name": "h264", "profile": "High", "level": 41, "pix_fmt": "yuv420p", "disposition": { "attached_pic": 0 } },
                { "codec_type": "audio", "codec_name": "aac", "profile": "LC", "channel_layout": "5.1", "channels": 6, "disposition": { "attached_pic": 0 } },
                { "codec_type": "audio", "codec_name": "ac3", "disposition": { "attached_pic": 0 } }
              ],
              "format": { "format_name": "matroska,webm", "bit_rate": "2606999" }
            }
            """;

        private static VideoFile.StreamInfo Stream(string? format = "matroska,webm", string? video = "h264", string? pixels = "yuv420p", string? audio = "aac", string? audioProfile = "LC", double? bitRate = 5000000, string? layout = "stereo") =>
            new(format, video, pixels, "High", 40, audio, audioProfile, bitRate, layout);

        [Fact]
        public void StreamInfo_IsOfTheFirstVideoThatIsntAPictureAndTheFirstAudio()
        {
            VideoFile.StreamInfo? info = VideoFile.ParseStreamInfo(Probe, 600.0, 195584565);

            Assert.Equal(new VideoFile.StreamInfo("matroska,webm", "h264", "yuv420p", "High", 41, "aac", "LC", 2606999, "5.1", 0, 6), info);
        }

        [Fact]
        public void StreamInfo_WithoutABitrate_TakesItOfTheSizeAndDuration()
        {
            VideoFile.StreamInfo? info = VideoFile.ParseStreamInfo("""{ "streams": [], "format": { "format_name": "mov,mp4,m4a,3gp,3g2,mj2" } }""", 100.0, 50000000);

            Assert.Equal(4000000, info?.BitRate);
            Assert.Null(info?.VideoCodec);
        }

        [Fact]
        public void StreamInfo_TellsOfTheRotationOfTheVideo()
        {
            const string probe = """{ "streams": [ { "codec_type": "video", "codec_name": "h264", "side_data_list": [ { "rotation": -90 } ] } ], "format": { "format_name": "mov,mp4,m4a,3gp,3g2,mj2", "bit_rate": "6000000" } }""";

            VideoFile.StreamInfo? info = VideoFile.ParseStreamInfo(probe, 60.0, 1000);

            Assert.Equal(-90, info?.Rotation);
            Assert.False(VideoFile.CanCopyVideo(info! with { PixelFormat = "yuv420p" }));
            Assert.True(VideoFile.CanCopyVideo(info! with { PixelFormat = "yuv420p", Rotation = 0 }));
        }

        [Fact]
        public void StreamInfo_OfAnUnreadableProbe_IsNull()
        {
            Assert.Null(VideoFile.ParseStreamInfo("not json", 60.0, 1000));
        }

        [Theory]
        [InlineData("matroska,webm")]
        [InlineData("mov,mp4,m4a,3gp,3g2,mj2")]
        public void Video_OfH264_InMatroskaOrMP4_IsCopied(string format)
        {
            Assert.True(VideoFile.CanCopyVideo(Stream(format: format)));
        }

        [Theory]
        [InlineData("avi", "h264", "yuv420p", 5000000.0)]
        [InlineData("mpegts", "h264", "yuv420p", 5000000.0)]
        [InlineData("matroska,webm", "hevc", "yuv420p", 5000000.0)]
        [InlineData("matroska,webm", "h264", "yuv420p10le", 5000000.0)]
        [InlineData("matroska,webm", "h264", "yuv422p", 5000000.0)]
        [InlineData("matroska,webm", "h264", "yuv420p", 25000000.0)]
        [InlineData("matroska,webm", "h264", "yuv420p", null)]
        public void Video_ThatBrowsersOrThePlayerCantTake_IsTranscoded(string format, string codec, string pixels, double? bitRate)
        {
            Assert.False(VideoFile.CanCopyVideo(Stream(format: format, video: codec, pixels: pixels, bitRate: bitRate)));
        }

        [Theory]
        [InlineData("aac", "LC", "stereo", true)]
        [InlineData("aac", "LC", "mono", true)]
        [InlineData("aac", "LC", "5.1", true)]
        [InlineData("aac", "LC", "5.1(side)", false)]
        [InlineData("aac", "LC", null, false)]
        [InlineData("aac", "HE-AAC", "stereo", false)]
        [InlineData("ac3", null, "5.1(side)", false)]
        [InlineData(null, null, null, false)]
        public void Audio_IsCopiedWhenItsAACLCOfAStandardLayout(string? codec, string? profile, string? layout, bool copied)
        {
            Assert.Equal(copied, VideoFile.CanCopyAudio(Stream(audio: codec, audioProfile: profile, layout: layout)));
        }

        [Theory]
        [InlineData("High", 41, "avc1.640029,mp4a.40.2")]
        [InlineData("Main", 30, "avc1.4d401e,mp4a.40.2")]
        [InlineData("Constrained Baseline", 30, "avc1.42e01e,mp4a.40.2")]
        [InlineData("High", null, "avc1.640028,mp4a.40.2")]
        public void OriginalCodecs_AreOfTheProfileAndLevel(string profile, int? level, string expected)
        {
            Assert.Equal(expected, VideoFile.OriginalCodecs(new VideoFile.StreamInfo("matroska,webm", "h264", "yuv420p", profile, level, "aac", "LC", 1)));
        }

        // ── Keyframes ─────────────────────────────────────────────────────────────

        [Fact]
        public void KeyframeProbe_SeeksToEveryStepOfTheSegmentDuration()
        {
            string[] arguments = VideoFile.BuildKeyframeArguments(Path, 60.5, 10);

            Assert.Contains("-read_intervals 10%+#1,20%+#1,30%+#1,40%+#1,50%+#1,60%+#1", arguments);
            Assert.Contains("-select_streams V:0", arguments);
            Assert.Equal($"\"{Path}\"", arguments[^1]);
        }

        [Fact]
        public void KeyframeProbe_OfAVideoShorterThanASegment_ReadsTheFirstPacket()
        {
            Assert.Contains("-read_intervals %+#1", VideoFile.BuildKeyframeArguments(Path, 5.0, 10));
        }

        [Fact]
        public void Keyframes_AreReadOfTheProbe()
        {
            Assert.Equal([9.6, 19.353], VideoFile.ParseKeyframes("9.600000,K__\n19.353000,K__\n"));
            Assert.Equal([], VideoFile.ParseKeyframes(""));
        }

        [Theory]
        [InlineData("9.600000,K__\n12.000000,___\n")]
        [InlineData("9.600000,K__\nN/A,K__\n")]
        [InlineData("9.600000\n")]
        public void Keyframes_OfAPacketThatIsntOne_AreNone(string csv)
        {
            Assert.Null(VideoFile.ParseKeyframes(csv));
        }

        [Fact]
        public void KeyframeStarts_AreALittleBeforeEachKeyframe()
        {
            Assert.Equal([0, 9.599, 19.199, 28.799], VideoFile.KeyframeStarts([9.6, 19.2, 28.8], 35.0));
        }

        [Fact]
        public void KeyframeStarts_SkipAKeyframeFoundTwiceOrTooCloseToTheOneBeforeOrTheEnd()
        {
            // A keyframe at the start for the first step, the same for two steps, one too close
            // to the one before it and one too close to the end
            Assert.Equal([0, 19.352, 29.779], VideoFile.KeyframeStarts([0, 19.353, 19.353, 19.7, 29.78, 59.8], 60.0));
        }

        [Fact]
        public void StartDurations_RunToTheNextStartAndTheEnd()
        {
            List<double> durations = VideoFile.StartDurations([0, 9.599, 19.199], 25.0);

            Assert.Equal(3, durations.Count);
            Assert.Equal(9.599, durations[0], 6);
            Assert.Equal(9.6, durations[1], 6);
            Assert.Equal(5.801, durations[2], 6);
        }

        [Fact]
        public void MediaPlaylist_TargetsTheLongestSegmentRounded()
        {
            Assert.Contains("#EXT-X-TARGETDURATION:19\n", VideoFile.BuildMediaPlaylist([19.352, 10.427], 10).Replace("\r", ""));
            Assert.Contains("#EXT-X-TARGETDURATION:11\n", VideoFile.BuildMediaPlaylist([10.5, 9.0], 10).Replace("\r", ""));
            Assert.Contains("#EXT-X-TARGETDURATION:10\n", VideoFile.BuildMediaPlaylist([9.599, 10.4], 10).Replace("\r", ""));
        }

        [Fact]
        public void MediaPlaylist_ListsTheSegmentsOfTheQuality()
        {
            string playlist = VideoFile.BuildMediaPlaylist([9.599, 0.501], 10, "480").Replace("\r", "");

            Assert.Contains("#EXTINF:9.599000,\n480/00000.ts\n#EXTINF:.501000,\n480/00001.ts\n#EXT-X-ENDLIST", playlist);
        }

        // ── Master playlist of a copy ─────────────────────────────────────────────

        [Fact]
        public void MasterPlaylist_OfACopy_HasItInPlaceOfTheQualityOfItsSize()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(1920, 800), (6146574, "avc1.640028,mp4a.40.2")).Replace("\r", "");

            Assert.StartsWith("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-STREAM-INF:BANDWIDTH=6146574,RESOLUTION=1920x800,CODECS=\"avc1.640028,mp4a.40.2\"\noriginal.m3u8\n", playlist);
            Assert.DoesNotContain("1080.m3u8", playlist);
            Assert.Contains("720.m3u8", playlist);
            Assert.Contains("240.m3u8", playlist);
        }

        [Fact]
        public void MasterPlaylist_OfACopy_LeavesOutTheQualitiesOfAHigherBitrate()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(1920, 800), (2606999, "avc1.640029,mp4a.40.2"));

            Assert.Contains("original.m3u8", playlist);
            Assert.DoesNotContain("1080.m3u8", playlist);
            Assert.DoesNotContain("720.m3u8", playlist);
            Assert.Contains("480.m3u8", playlist);
        }

        [Fact]
        public void MasterPlaylist_OfACopyOfAnUnknownSize_HasTheCopyAlone()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(), (3000000, "avc1.640028,mp4a.40.2")).Replace("\r", "");

            Assert.Contains("#EXT-X-STREAM-INF:BANDWIDTH=3000000,CODECS=\"avc1.640028,mp4a.40.2\"\noriginal.m3u8\n", playlist);
            Assert.Single(playlist.Split('\n'), line => line.EndsWith(".m3u8"));
        }

        // ── Copy ──────────────────────────────────────────────────────────────────

        private static string[] Copy(double start = 9.599, double? time = 9.6, bool copyAudio = true, string quality = "", FFmpegSettings? settings = null, int? channels = null) =>
            VideoFile.BuildSegmentArguments(Path, quality, start, time, settings ?? Settings(), null, true, copyAudio, channels);

        [Fact]
        public void Copy_CopiesTheVideoAndAudioOfTheSegmentAlone()
        {
            string[] arguments = Copy();

            Assert.Equal(
            [
                "-noaccurate_seek",
                "-ss 9.599",
                "-copyts",
                $"-i \"{Path}\"",
                "-map 0:V:0",
                "-map 0:a:0?",
                "-c:v copy",
                "-bsf:v h264_mp4toannexb,dump_extra=freq=keyframe,noise=drop=lt(pts*tb\\,9.599)+gte(pts*tb\\,19.199)",
                "-c:a copy",
                "-bsf:a noise=drop=lt(pts*tb\\,9.599)+gte(pts*tb\\,19.199)",
                "-to 20.199",
                "-avoid_negative_ts disabled",
                "-f mpegts",
                "pipe:1",
            ], arguments);
        }

        [Fact]
        public void Copy_OfTheFirstSegment_NeitherSeeksNorDropsBeforeIt()
        {
            string[] arguments = Copy(start: 0, time: 9.599);

            Assert.DoesNotContain(arguments, argument => argument.StartsWith("-ss") || argument == "-noaccurate_seek" || argument.Contains("lt(pts"));
            Assert.Contains("-bsf:v h264_mp4toannexb,dump_extra=freq=keyframe,noise=drop=gte(pts*tb\\,9.599)", arguments);
        }

        [Fact]
        public void Copy_OfTheLastSegment_ReadsToTheEnd()
        {
            string[] arguments = Copy(start: 57.599, time: null);

            Assert.DoesNotContain(arguments, argument => argument.StartsWith("-to") || argument.Contains("gte(pts"));
            Assert.Contains("-bsf:v h264_mp4toannexb,dump_extra=freq=keyframe,noise=drop=lt(pts*tb\\,57.599)", arguments);
        }

        [Fact]
        public void Copy_TranscodesAudioItCantCopy_OfTheSegmentAlone()
        {
            string[] arguments = Copy(copyAudio: false, settings: Settings(dca: "ac3"));

            Assert.Contains("-c:a aac", arguments);
            Assert.Contains($"-af atrim=start=9.599:end=19.199,{VideoFile.AudioLayout}", arguments);
            Assert.DoesNotContain(arguments, argument => argument.StartsWith("-bsf:a"));
            Assert.True(IndexOf(arguments, "-c:a ac3") < Input(arguments));
        }

        [Fact]
        public void Copy_OfTheWholeVideo_KeepsTheAudioLayoutAlone()
        {
            Assert.Contains($"-af {VideoFile.AudioLayout}", Copy(start: 0, time: null, copyAudio: false));
        }

        [Fact]
        public void Copy_UsesNeitherHardwareNorAVideoEncoder()
        {
            string[] arguments = Copy(settings: Settings(hwaccel: "videotoolbox", ecv: "h264_videotoolbox", dcv: "h264"));

            Assert.DoesNotContain(arguments, argument => argument.StartsWith("-hwaccel") || argument.Contains("videotoolbox") || argument == "-c:v h264");
        }

        [Theory]
        [InlineData("720")]
        [InlineData("1080p")]
        [InlineData("4k")]
        public void Copy_OfAQuality_IsTranscodedOfTheSameSegment(string quality)
        {
            string[] arguments = Copy(quality: quality);

            Assert.Contains("-c:v libx264", arguments);
            Assert.Contains("-ss 9.599", arguments);
            Assert.Contains("-t 9.6", arguments);
            Assert.DoesNotContain("-noaccurate_seek", arguments);
        }

        [Fact]
        public void Copy_IgnoresTheCurrentCulture()
        {
            CultureInfo culture = CultureInfo.CurrentCulture;

            try
            {
                CultureInfo comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                comma.NumberFormat.NumberDecimalSeparator = ",";
                CultureInfo.CurrentCulture = comma;

                string[] arguments = Copy();

                Assert.Contains("-ss 9.599", arguments);
                Assert.Contains("-to 20.199", arguments);
                Assert.Contains(arguments, argument => argument.Contains("gte(pts*tb\\,19.199)"));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        // ── Audio bitrate ─────────────────────────────────────────────────────────

        [Theory]
        [InlineData(6, null, 384)]
        [InlineData(8, null, 384)]
        [InlineData(2, null, 192)]
        [InlineData(1, null, 96)]
        [InlineData(null, null, 192)]
        [InlineData(6, 1080, 384)]
        [InlineData(6, 720, 384)]
        [InlineData(6, 480, 128)]
        [InlineData(1, 240, 96)]
        public void AudioBitRate_IsOfTheChannels(int? channels, int? height, int expected)
        {
            Assert.Equal(expected, VideoFile.AudioBitRate(channels, height));
        }

        [Theory]
        [InlineData("", 6, "-b:a 384k")]
        [InlineData("1080", 6, "-b:a 384k")]
        [InlineData("480", 6, "-b:a 128k")]
        [InlineData("", 2, "-b:a 192k")]
        [InlineData("", null, "-b:a 192k")]
        public void TranscodedAudio_HasTheBitrateOfItsChannels(string quality, int? channels, string expected)
        {
            string[] arguments = VideoFile.BuildSegmentArguments(Path, quality, 3, 10, 1, 60.0, Settings(), null, channels);

            Assert.Single(arguments, argument => argument.StartsWith("-b:a"));
            Assert.Contains(expected, arguments);
            Assert.True(Input(arguments) < IndexOf(arguments, expected));
        }

        [Fact]
        public void Copy_TranscodesAudioAtTheBitrateOfItsChannels_AndCopiesItAsItIs()
        {
            Assert.Contains("-b:a 384k", Copy(copyAudio: false, channels: 6));
            Assert.DoesNotContain(Copy(copyAudio: true, channels: 6), argument => argument.StartsWith("-b:a"));
        }

        // ── Start ─────────────────────────────────────────────────────────────────

        [Theory]
        [InlineData(123.4567, 600.0, 123.457)]
        [InlineData(5.0, null, 5.0)]
        [InlineData(0.0, 600.0, null)]
        [InlineData(-3.0, 600.0, null)]
        [InlineData(600.0, 600.0, null)]
        [InlineData(double.NaN, 600.0, null)]
        [InlineData(double.PositiveInfinity, null, null)]
        [InlineData(null, 600.0, null)]
        public void StartOffset_IsWithinTheVideo(double? start, double? length, double? expected)
        {
            Assert.Equal(expected, VideoFile.StartOffset(start, length));
        }

        [Fact]
        public void MasterPlaylist_PassesTheStartOnToEachQuality()
        {
            string playlist = VideoFile.BuildMasterPlaylist(new ResolutionType(1920, 800), (6146574, "avc1.640028,mp4a.40.2"), 123.5).Replace("\r", "");

            Assert.Contains("\noriginal.m3u8?start=123.5\n", playlist);
            Assert.Contains("\n720.m3u8?start=123.5\n", playlist);
            Assert.DoesNotContain(playlist.Split('\n'), line => line.EndsWith(".m3u8"));
        }

        [Fact]
        public void MasterPlaylist_OfAnUnknownSize_PassesTheStartOnToo()
        {
            Assert.Contains("original.m3u8?start=42\n", VideoFile.BuildMasterPlaylist(new ResolutionType(), null, 42).Replace("\r", ""));
        }

        [Fact]
        public void MediaPlaylist_TellsThePlayerWhereToStart()
        {
            string playlist = VideoFile.BuildMediaPlaylist([10, 10], 10, "", 123.5).Replace("\r", "");

            Assert.Contains("#EXT-X-PLAYLIST-TYPE:VOD\n#EXT-X-START:TIME-OFFSET=123.5,PRECISE=YES\n", playlist);
            Assert.DoesNotContain("EXT-X-START", VideoFile.BuildMediaPlaylist([10, 10], 10));
        }

        [Fact]
        public void Start_IgnoresTheCurrentCulture()
        {
            CultureInfo culture = CultureInfo.CurrentCulture;

            try
            {
                CultureInfo comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                comma.NumberFormat.NumberDecimalSeparator = ",";
                CultureInfo.CurrentCulture = comma;

                Assert.Contains("TIME-OFFSET=123.5,", VideoFile.BuildMediaPlaylist([10], 10, "", 123.5));
                Assert.Contains("?start=123.5", VideoFile.BuildMasterPlaylist(new ResolutionType(1920, 1080), null, 123.5));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        // ── A video turned a quarter ──────────────────────────────────────────────

        [Theory]
        [InlineData(90)]
        [InlineData(-90)]
        [InlineData(270)]
        [InlineData(-270)]
        [InlineData(450)]
        public void Upright_OfAVideoTurnedAQuarter_SwapsItsSides(int rotation)
        {
            var upright = VideoFile.Upright(new ResolutionType(1920, 1080), rotation);

            Assert.Equal((1080L, 1920L), (upright.Width, upright.Height));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(180)]
        [InlineData(-180)]
        [InlineData(360)]
        public void Upright_OfAVideoNotTurnedAQuarter_IsItsSize(int rotation)
        {
            var upright = VideoFile.Upright(new ResolutionType(1920, 1080), rotation);

            Assert.Equal((1920L, 1080L), (upright.Width, upright.Height));
        }

        [Fact]
        public void Upright_OfAVideoOfAnUnknownSize_IsUnknown()
        {
            var upright = VideoFile.Upright(new ResolutionType(null, null), 90);

            Assert.Equal((null, null), (upright.Width, upright.Height));
        }

        // a phone held upright: coded as it lies, 1920 by 1080, and turned a quarter when it's shown
        private static VideoFile.SegmentPlan Turned(int rotation) => new(new VideoFile.StreamInfo("mov,mp4,m4a,3gp,3g2,mj2", "hevc", "yuv420p", "Main", 120, "aac", "LC", 8000000, "stereo", rotation, 2), null);

        [Theory]
        [InlineData(90)]
        [InlineData(-90)]
        public void Arguments_OfAVideoTurnedAQuarter_ScaleItAsItsShown(int rotation)
        {
            var (arguments, _) = VideoFile.TranscodeArguments("/clip.mov", Turned(rotation), 60.0, new ResolutionType(1920, 1080), Settings(), "720", 0, 10, 1)!.Value;

            // fitted upright in the frame of 720 by 1280, where it was squeezed into 1280 by 720
            Assert.Contains(arguments, argument => argument.Contains("scale=720:1280"));
            Assert.DoesNotContain(arguments, argument => argument.Contains("scale=1280:720"));
        }

        [Fact]
        public void Arguments_OfAVideoNotTurned_ScaleItAsItsCoded()
        {
            var (arguments, _) = VideoFile.TranscodeArguments("/clip.mov", Turned(0), 60.0, new ResolutionType(1920, 1080), Settings(), "720", 0, 10, 1)!.Value;

            Assert.Contains(arguments, argument => argument.Contains("scale=1280:720"));
        }

        [Fact]
        public void MasterPlaylist_OfAVideoTurnedAQuarter_IsUpright()
        {
            string playlist = VideoFile.BuildMasterPlaylist(VideoFile.Upright(new ResolutionType(1920, 1080), 90));

            Assert.Equal("1080.m3u8", Variants(playlist)[0]);
            Assert.Contains("RESOLUTION=1080x1920,", playlist);
            Assert.Contains("RESOLUTION=720x1280,", playlist);
        }

        // ── The plan of the segments kept ─────────────────────────────────────────

        private static readonly VideoFile.SegmentPlan Failed = new(null, null) { Failed = true };

        private static readonly VideoFile.SegmentPlan Transcoded = new(new VideoFile.StreamInfo("matroska,webm", "hevc", "yuv420p10le", "Main 10", 150, "aac", "LC", 5000000), null);

        [Fact]
        public void SegmentPlan_IsProbedOnceAndKept()
        {
            ConcurrentDictionary<string, (VideoFile.SegmentPlan Plan, long Probed)> plans = new();
            int probes = 0;

            VideoFile.SegmentPlan Resolve(bool opening, long now) => VideoFile.ResolveSegmentPlan(plans, "film", opening, now, () => { probes++; return Keyframes; });

            var first = Resolve(true, 0);

            Assert.Same(first, Resolve(false, 1000));
            Assert.Same(first, Resolve(true, 10 * VideoFile.SegmentPlanRetryMilliseconds));
            Assert.Equal(1, probes);
        }

        [Fact]
        public void SegmentPlan_OfAVideoThatCantBeCopied_IsNeverProbedAgain()
        {
            ConcurrentDictionary<string, (VideoFile.SegmentPlan Plan, long Probed)> plans = new();
            int probes = 0;

            VideoFile.SegmentPlan Resolve(bool opening, long now) => VideoFile.ResolveSegmentPlan(plans, "film", opening, now, () => { probes++; return Transcoded; });

            Resolve(true, 0);
            Resolve(true, 10 * VideoFile.SegmentPlanRetryMilliseconds);

            Assert.Equal(1, probes);
        }

        [Fact]
        public void SegmentPlan_WhoseProbeFailed_IsProbedAgainWhenTheVideoIsOpenedNext()
        {
            ConcurrentDictionary<string, (VideoFile.SegmentPlan Plan, long Probed)> plans = new();
            Queue<VideoFile.SegmentPlan> probed = new([Failed, Keyframes]);

            VideoFile.SegmentPlan Resolve(bool opening, long now) => VideoFile.ResolveSegmentPlan(plans, "film", opening, now, probed.Dequeue);

            Assert.True(Resolve(true, 0).Failed);
            Assert.True(Resolve(true, VideoFile.SegmentPlanRetryMilliseconds).Copy);
            Assert.Empty(probed);
        }

        [Fact]
        public void SegmentPlan_WhoseProbeFailed_IsKeptWhileTheVideoIsPlayed()
        {
            ConcurrentDictionary<string, (VideoFile.SegmentPlan Plan, long Probed)> plans = new();
            int probes = 0;

            VideoFile.SegmentPlan Resolve(bool opening, long now) => VideoFile.ResolveSegmentPlan(plans, "film", opening, now, () => { probes++; return Failed; });

            Resolve(true, 0);

            // The playlists of its qualities and its segments, however much later, are of the plan it was opened with
            Assert.True(Resolve(false, 100 * VideoFile.SegmentPlanRetryMilliseconds).Failed);
            Assert.Equal(1, probes);
        }

        [Fact]
        public void SegmentPlan_WhoseProbeFailedJustNow_IsNotProbedAgainYet()
        {
            ConcurrentDictionary<string, (VideoFile.SegmentPlan Plan, long Probed)> plans = new();
            int probes = 0;

            VideoFile.SegmentPlan Resolve(bool opening, long now) => VideoFile.ResolveSegmentPlan(plans, "film", opening, now, () => { probes++; return Failed; });

            Resolve(true, 0);
            Resolve(true, VideoFile.SegmentPlanRetryMilliseconds - 1);

            Assert.Equal(1, probes);

            Resolve(true, VideoFile.SegmentPlanRetryMilliseconds);

            Assert.Equal(2, probes);

            // and is then left for as long again
            Resolve(true, 2 * VideoFile.SegmentPlanRetryMilliseconds - 1);

            Assert.Equal(2, probes);
        }

        [Fact]
        public void SegmentPlan_OfAnotherVideo_IsItsOwn()
        {
            ConcurrentDictionary<string, (VideoFile.SegmentPlan Plan, long Probed)> plans = new();

            Assert.True(VideoFile.ResolveSegmentPlan(plans, "one", true, 0, () => Failed).Failed);
            Assert.True(VideoFile.ResolveSegmentPlan(plans, "other", true, 0, () => Keyframes).Copy);
            Assert.True(VideoFile.ResolveSegmentPlan(plans, "one", false, 0, () => Keyframes).Failed);
        }

        // ── Arguments of a segment ────────────────────────────────────────────────

        private static VideoFile.SegmentPlan Keyframes => new(new VideoFile.StreamInfo("matroska,webm", "h264", "yuv420p", "High", 40, "ac3", null, 5000000, "5.1(side)", 0, 6), [0, 9.599, 19.199]);

        [Fact]
        public void Arguments_OfAPlanOfKeyframes_AreOfTheSegmentBetweenThem()
        {
            var (arguments, seconds) = VideoFile.TranscodeArguments("/clip.mkv", Keyframes, 25.0, new ResolutionType(1920, 1080), Settings(), "720", 1, 10, 1)!.Value;

            Assert.Contains("-ss 9.599", arguments);
            Assert.Contains("-t 9.6", arguments);
            Assert.Contains("-b:a 384k", arguments);
            Assert.Equal(9.6, seconds, 6);
        }

        [Fact]
        public void Arguments_OfTheLastSegmentOfAPlanOfKeyframes_RunToTheEnd()
        {
            var (arguments, seconds) = VideoFile.TranscodeArguments("/clip.mkv", Keyframes, 25.0, new ResolutionType(1920, 1080), Settings(), "720", 2, 10, 1)!.Value;

            Assert.Contains("-ss 19.199", arguments);
            Assert.DoesNotContain(arguments, argument => argument.StartsWith("-t "));
            Assert.Equal(5.801, seconds, 6);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(3)]
        public void Arguments_OfASegmentAPlanOfKeyframesHasnt_AreNone(int sequence)
        {
            Assert.Null(VideoFile.TranscodeArguments("/clip.mkv", Keyframes, 25.0, new ResolutionType(1920, 1080), Settings(), "720", sequence, 10, 1));
        }

        [Fact]
        public void Arguments_OfEvenSteps_AreOfTheStepOfTheSegment()
        {
            var (arguments, seconds) = VideoFile.TranscodeArguments("/clip.mkv", VideoFile.SegmentPlan.None, 60.006, new ResolutionType(1920, 1080), Settings(), "", 5, 10, 1)!.Value;

            Assert.Contains("-ss 50", arguments);
            Assert.Contains("-t 10.006", arguments);
            Assert.Equal(10, seconds);
        }

        [Theory]
        [InlineData(6)]
        [InlineData(-1)]
        public void Arguments_OfEvenStepsPastTheEnd_AreNone(int sequence)
        {
            Assert.Null(VideoFile.TranscodeArguments("/clip.mkv", VideoFile.SegmentPlan.None, 60.006, new ResolutionType(1920, 1080), Settings(), "", sequence, 10, 1));
        }

        [Fact]
        public void Arguments_OfEvenSteps_OfAVideoOfAnUnknownDuration_AreThere()
        {
            Assert.NotNull(VideoFile.TranscodeArguments("/clip.mkv", VideoFile.SegmentPlan.None, null, new ResolutionType(), Settings(), "", 6, 10, 1));
        }

        // ── Cancelling ────────────────────────────────────────────────────────────

        [Fact]
        public void FFmpeg_CancelledBeforeItStarts_IsntRun()
        {
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();

            // An executable that isn't there throws when it's started
            Assert.Null(VideoFile.FFmpeg("/no/such/executable", ["-version"], 1000, true, null, cancellation.Token));
        }

        [Fact]
        public async Task FFmpeg_CancelledWhileItRuns_IsStoppedAtOnce()
        {
            // Any executable that runs long enough stands in for FFmpeg, which the CI hasn't
            if (OperatingSystem.IsWindows()) return;

            using CancellationTokenSource cancellation = new();
            Stopwatch watch = Stopwatch.StartNew();
            Task<byte[]?> run = Task.Run(() => VideoFile.FFmpeg("sleep", ["30"], 60000, true, null, cancellation.Token));

            Assert.NotSame(run, await Task.WhenAny(run, Task.Delay(300)));
            cancellation.Cancel();

            Assert.True(run == await Task.WhenAny(run, Task.Delay(10000)), "It ran on after it was cancelled");
            Assert.Null(await run);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
        }

        [Fact]
        public void FFmpeg_NotCancelled_ReturnsItsOutput()
        {
            if (OperatingSystem.IsWindows()) return;

            using CancellationTokenSource cancellation = new();
            byte[]? output = VideoFile.FFmpeg("echo", ["segment"], 10000, true, null, cancellation.Token);

            Assert.Equal("segment\n", System.Text.Encoding.UTF8.GetString(output!));
        }
    }
}
