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
using Xunit;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests what's read of what ffprobe says of a video for its details, of the JSON it writes
    /// of the videos of a phone, of a camera and of a Matroska.
    /// </summary>
    public class MediaMetadataVideoTests
    {
        private static Models.VideoMetadata? Parse(string json) => MediaMetadata.ParseVideo(Encoding.UTF8.GetBytes(json));

        // Of an iPhone, as ffprobe writes it of one, trimmed
        private const string Phone = """
        {
            "streams": [
                {
                    "index": 0, "codec_name": "hevc", "profile": "Main 10", "codec_type": "video", "width": 3840, "height": 2160,
                    "pix_fmt": "yuv420p10le", "color_transfer": "arib-std-b67", "r_frame_rate": "30/1", "avg_frame_rate": "30000/1001",
                    "bit_rate": "48520113", "disposition": { "default": 1, "attached_pic": 0 },
                    "tags": { "language": "und", "handler_name": "Core Media Video" },
                    "side_data_list": [ { "side_data_type": "Display Matrix", "displaymatrix": "...", "rotation": -90 } ]
                },
                {
                    "index": 1, "codec_name": "aac", "profile": "LC", "codec_type": "audio", "sample_rate": "48000", "channels": 2,
                    "channel_layout": "stereo", "bit_rate": "187383", "disposition": { "default": 1 },
                    "tags": { "language": "und", "handler_name": "Core Media Audio" }
                },
                { "index": 2, "codec_type": "data", "codec_tag_string": "mebx", "tags": { "handler_name": "Core Media Metadata" } }
            ],
            "chapters": [],
            "format": {
                "format_name": "mov,mp4,m4a,3gp,3g2,mj2", "format_long_name": "QuickTime / MOV", "bit_rate": "48851339",
                "tags": {
                    "creation_time": "2026-06-01T04:30:00.000000Z",
                    "com.apple.quicktime.location.accuracy.horizontal": "4.712165",
                    "com.apple.quicktime.location.ISO6709": "-33.8568+151.2153+012.500/",
                    "com.apple.quicktime.make": "Apple",
                    "com.apple.quicktime.model": "iPhone 17 Pro",
                    "com.apple.quicktime.software": "27.2",
                    "com.apple.quicktime.creationdate": "2026-06-01T14:30:00+1000"
                }
            }
        }
        """;

        [Fact]
        public void ParseVideo_ReadsTheVideoOfAPhone()
        {
            var metadata = Parse(Phone)!;

            Assert.Equal("QuickTime / MOV", metadata.Format);
            Assert.Equal(48851339, metadata.Bitrate);
            Assert.Equal("Apple", metadata.Make);
            Assert.Equal("iPhone 17 Pro", metadata.Model);
            Assert.Equal("27.2", metadata.Software);
            Assert.Equal(-33.8568, metadata.Latitude);
            Assert.Equal(151.2153, metadata.Longitude);
            Assert.Equal(12.5, metadata.Altitude);
            Assert.Equal(new DateTimeOffset(2026, 6, 1, 14, 30, 0, TimeSpan.FromHours(10)), metadata.Recorded);
            Assert.Equal(TimeSpan.FromHours(10), metadata.Recorded!.Value.Offset);
            Assert.Null(metadata.Timecode);

            var video = Assert.Single(metadata.Video);
            Assert.Equal("hevc", video.Codec);
            Assert.Equal("Main 10", video.Profile);
            Assert.Equal(3840, video.Width);
            Assert.Equal(2160, video.Height);
            Assert.Equal(30000.0 / 1001, video.FrameRate);
            Assert.Equal(10, video.BitDepth);
            Assert.Equal("4:2:0", video.Chroma);
            Assert.Equal("HLG", video.Hdr);
            Assert.Equal(90, video.Rotation);

            var audio = Assert.Single(metadata.Audio);
            Assert.Equal("aac", audio.Codec);
            Assert.Equal(2, audio.Channels);
            Assert.Equal("stereo", audio.ChannelLayout);
            Assert.Equal(48000, audio.SampleRate);
            Assert.Null(audio.Language);
            Assert.Null(audio.Title);
            Assert.True(audio.Default);

            Assert.Empty(metadata.Subtitles);
            Assert.Empty(metadata.Chapters);
        }

        [Fact]
        public void ParseVideo_ReadsTheTracksTheTimecodeAndTheChaptersOfAMatroska()
        {
            var metadata = Parse("""
            {
                "streams": [
                    { "index": 0, "codec_name": "h264", "profile": "High", "codec_type": "video", "width": 1920, "height": 1080, "pix_fmt": "yuv420p",
                      "avg_frame_rate": "24000/1001", "tags": { "BPS": "8000000", "timecode": "01:00:00:00" } },
                    { "index": 1, "codec_name": "mjpeg", "codec_type": "video", "width": 600, "height": 600, "disposition": { "attached_pic": 1 } },
                    { "index": 2, "codec_name": "eac3", "codec_type": "audio", "channels": 6, "channel_layout": "5.1(side)", "sample_rate": "48000",
                      "disposition": { "default": 1 }, "tags": { "language": "eng", "BPS": "640000" } },
                    { "index": 3, "codec_name": "aac", "codec_type": "audio", "channels": 2, "disposition": { "default": 0 },
                      "tags": { "language": "swe", "title": "Commentary" } },
                    { "index": 4, "codec_name": "subrip", "codec_type": "subtitle", "disposition": { "default": 1, "forced": 0 }, "tags": { "language": "eng" } },
                    { "index": 5, "codec_name": "hdmv_pgs_subtitle", "codec_type": "subtitle", "disposition": { "default": 0, "forced": 1 },
                      "tags": { "language": "swe", "title": "Forced" } }
                ],
                "chapters": [
                    { "id": 1, "start_time": "0.000000", "end_time": "312.500000", "tags": { "title": "Opening" } },
                    { "id": 2, "start_time": "312.500000", "end_time": "640.000000", "tags": {} },
                    { "id": 3, "end_time": "700.000000" }
                ],
                "format": { "format_long_name": "Matroska / WebM", "tags": { "ENCODER": "Lavf61.7.100" } }
            }
            """)!;

            Assert.Equal("Lavf61.7.100", metadata.Encoder);
            Assert.Equal("01:00:00:00", metadata.Timecode);

            var video = Assert.Single(metadata.Video);
            Assert.Equal(8000000, video.Bitrate);
            Assert.Equal(8, video.BitDepth);
            Assert.Null(video.Hdr);
            Assert.Null(video.Rotation);

            Assert.Equal(2, metadata.Audio.Count);
            Assert.Equal(640000, metadata.Audio[0].Bitrate);
            Assert.Equal("eng", metadata.Audio[0].Language);
            Assert.Equal("5.1(side)", metadata.Audio[0].ChannelLayout);
            Assert.Equal("Commentary", metadata.Audio[1].Title);
            Assert.False(metadata.Audio[1].Default);

            Assert.Equal(2, metadata.Subtitles.Count);
            Assert.True(metadata.Subtitles[0].Default);
            Assert.True(metadata.Subtitles[1].Forced);
            Assert.Equal("Forced", metadata.Subtitles[1].Title);

            Assert.Equal(2, metadata.Chapters.Count);
            Assert.Equal("Opening", metadata.Chapters[0].Title);
            Assert.Equal(312.5, metadata.Chapters[1].Start);
            Assert.Equal(640, metadata.Chapters[1].End);
            Assert.Null(metadata.Chapters[1].Title);
        }

        [Fact]
        public void ParseVideo_ReadsTheTimecodeOfItsOwnStream()
        {
            var metadata = Parse("""
            { "streams": [ { "codec_type": "video", "codec_name": "prores" }, { "codec_type": "data", "tags": { "handler_name": "TimeCodeHandler", "timecode": "10:00:00;00" } } ], "format": {} }
            """)!;

            Assert.Equal("10:00:00;00", metadata.Timecode);
        }

        [Theory]
        [InlineData("""{ "color_transfer": "smpte2084" }""", "HDR10")]
        [InlineData("""{ "color_transfer": "arib-std-b67" }""", "HLG")]
        [InlineData("""{ "color_transfer": "smpte2084", "side_data_list": [ { "side_data_type": "DOVI configuration record", "dv_profile": 8 } ] }""", "Dolby Vision")]
        [InlineData("""{ "color_transfer": "bt709" }""", null)]
        public void ParseVideo_TellsTheHdr(string stream, string? hdr)
        {
            var metadata = Parse($$"""{ "streams": [ {{stream.TrimEnd('}')}}, "codec_type": "video" } ], "format": {} }""")!;

            Assert.Equal(hdr, Assert.Single(metadata.Video).Hdr);
        }

        [Theory]
        [InlineData("""{ "side_data_list": [ { "side_data_type": "Display Matrix", "rotation": 90 } ] }""", 270)]
        [InlineData("""{ "side_data_list": [ { "side_data_type": "Display Matrix", "rotation": -180 } ] }""", 180)]
        [InlineData("""{ "tags": { "rotate": "90" } }""", 90)]
        [InlineData("""{ "side_data_list": [ { "side_data_type": "Display Matrix", "rotation": 0 } ] }""", null)]
        public void ParseVideo_TellsTheRotation(string stream, int? rotation)
        {
            var metadata = Parse($$"""{ "streams": [ {{stream.TrimEnd('}')}}, "codec_type": "video" } ], "format": {} }""")!;

            Assert.Equal(rotation, Assert.Single(metadata.Video).Rotation);
        }

        [Fact]
        public void ParseVideo_ReadsTheCameraAndTheLocationOfAnAndroidPhone()
        {
            var metadata = Parse("""
            { "streams": [], "format": { "tags": {
                "com.android.manufacturer": "Google", "com.android.model": "Pixel 10", "com.android.version": "17",
                "location": "+59.3293+018.0686/", "location-eng": "+59.3293+018.0686/", "creation_time": "2026-06-01T12:30:00.000000Z" } } }
            """)!;

            Assert.Equal("Google", metadata.Make);
            Assert.Equal("Pixel 10", metadata.Model);
            Assert.Equal("17", metadata.Software);
            Assert.Equal(59.3293, metadata.Latitude);
            Assert.Equal(18.0686, metadata.Longitude);
            Assert.Null(metadata.Altitude);
            Assert.Equal(new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero), metadata.Recorded);
        }

        [Fact]
        public void ParseVideo_TakesTheCreationTimeOfNoCameraForNoRecording()
        {
            var metadata = Parse("""{ "streams": [], "format": { "tags": { "creation_time": "2026-06-01T12:30:00.000000Z", "encoder": "Lavf61.7.100" } } }""")!;

            Assert.Null(metadata.Recorded);
        }

        [Fact]
        public void ParseVideo_OfWhatIsNoJsonOfAVideo_ReadsNothing()
        {
            Assert.Null(Parse("not json"));
            Assert.Null(Parse("[]"));

            var empty = Parse("{}")!;
            Assert.Empty(empty.Video);
            Assert.Null(empty.Format);
        }

        [Theory]
        [InlineData("30000/1001", 29.97003)]
        [InlineData("25/1", 25.0)]
        [InlineData("0/0", null)]
        [InlineData("30/0", null)]
        [InlineData(null, null)]
        public void FrameRate_ReadsTheFraction(string? value, double? rate)
        {
            var result = MediaMetadata.FrameRate(value);

            if (rate == null) Assert.Null(result);
            else Assert.Equal(rate.Value, result!.Value, 5);
        }

        [Theory]
        [InlineData("yuv420p", null, 8)]
        [InlineData("yuv420p10le", null, 10)]
        [InlineData("yuv422p12be", null, 12)]
        [InlineData("yuv420p", 10L, 10)]
        [InlineData("rgb24", null, null)]
        [InlineData(null, null, null)]
        public void BitDepth_ReadsThePixelFormat(string? pixelFormat, long? bitsPerRawSample, int? depth)
        {
            Assert.Equal(depth, MediaMetadata.BitDepth(pixelFormat, bitsPerRawSample));
        }

        [Theory]
        [InlineData("+59.3293+018.0686/", 59.3293, 18.0686, null)]
        [InlineData("-33.8568+151.2153+012.500/", -33.8568, 151.2153, 12.5)]
        [InlineData("+31.5000+035.5000-430.000/", 31.5, 35.5, -430.0)]
        public void Location_ReadsIso6709(string value, double latitude, double longitude, double? altitude)
        {
            var location = MediaMetadata.Location(value)!.Value;

            Assert.Equal(latitude, location.Latitude);
            Assert.Equal(longitude, location.Longitude);
            Assert.Equal(altitude, location.Altitude);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("somewhere")]
        [InlineData("+95.0000+018.0686/")]
        [InlineData("+59.3293+190.0000/")]
        public void Location_OfNoneOrABrokenOne_IsNothing(string? value)
        {
            Assert.Null(MediaMetadata.Location(value));
        }

        [Theory]
        [InlineData("""{ "format": { "tags": { "com.apple.quicktime.location.ISO6709": "-33.8568+151.2153+012.500/" } } }""", -33.8568, 151.2153)]
        [InlineData("""{ "format": { "tags": { "LOCATION": "+59.3293+018.0686/" } } }""", 59.3293, 18.0686)]
        public void VideoLocation_ReadsTheTagsOfTheContainer(string json, double latitude, double longitude)
        {
            using var probed = System.Text.Json.JsonDocument.Parse(json);

            Assert.Equal(new LocationType(latitude, longitude), MediaMetadata.VideoLocation(probed.RootElement));
        }

        [Theory]
        [InlineData("""{ "format": { "tags": { "encoder": "Lavf61.7.100" } } }""")]
        [InlineData("""{ "format": { } }""")]
        [InlineData("""{ }""")]
        [InlineData("""[]""")]
        public void VideoLocation_OfAVideoThatDoesNotSay_IsNothing(string json)
        {
            using var probed = System.Text.Json.JsonDocument.Parse(json);

            Assert.False(MediaMetadata.VideoLocation(probed.RootElement).Valid);
        }

        [Fact]
        public void Date_TakesNoneOfTheEpoch()
        {
            Assert.Null(MediaMetadata.Date("1904-01-01T00:00:00.000000Z"));
            Assert.Null(MediaMetadata.Date("1970-01-01T00:00:00.000000Z"));
            Assert.Null(MediaMetadata.Date("yesterday"));
            Assert.Equal(TimeSpan.FromHours(-5), MediaMetadata.Date("2026-06-01T09:30:00-0500")!.Value.Offset);
        }

        [Theory]
        [InlineData("SoundHandler", null)]
        [InlineData("Core Media Audio", null)]
        [InlineData("ISO Media file produced by Google Inc.", null)]
        [InlineData("Director's commentary", "Director's commentary")]
        public void Handler_LeavesOutTheNamesOfTheMuxers(string name, string? title)
        {
            Assert.Equal(title, MediaMetadata.Handler(name));
        }
        // ── What a DV video says in its frames ───────────────────────────────────

        // A DV frame of the blocks given, each of 80 bytes and of a kind told by its first byte:
        // the header says whether it's of 50 fields a second, as PAL is
        private static byte[] DvFrame(bool fifty, byte[]? subcode = null, byte[]? auxiliary = null, int blocks = 150 * 12)
        {
            byte[] frame = new byte[blocks * 80];
            Array.Fill(frame, (byte)0xFF);

            // the kinds of the blocks of a sequence: a header, two of subcode, three of auxiliary, and video
            for (int block = 0; block < blocks; block++)
            {
                int kind = (block % 150) switch { 0 => 0, 1 or 2 => 1, 3 or 4 or 5 => 2, _ => 4 };
                frame[block * 80] = (byte)((kind << 5) | 0x1F);
            }

            frame[3] = (byte)(fifty ? 0xBF : 0x3F);

            // the first pack of the first subcode block, after the 3 bytes of the block and the 3 of the pack
            subcode?.CopyTo(frame, 80 + 6);
            // the third pack of the third auxiliary block
            auxiliary?.CopyTo(frame, (5 * 80) + 3 + (2 * 5));

            return frame;
        }

        [Fact]
        public void ParseDv_ReadsTheTimecodeAndWhenItWasRecorded_OfAFrameOfACamcorder()
        {
            // the packs of the first frame of a tape of 2003, as they are in it
            byte[] frame = DvFrame(fifty: true, subcode: [0x13, 0xE3, 0x84, 0x89, 0xC0], auxiliary: [0x62, 0xFF, 0xE0, 0xE5, 0x03, 0x63, 0xFF, 0x81, 0x88, 0xD1]);

            var (timecode, recorded) = MediaMetadata.ParseDv(frame);

            Assert.Equal("00:09:04:23", timecode);
            Assert.Equal(new DateTime(2003, 5, 20, 11, 8, 1), recorded);
            Assert.Equal(DateTimeKind.Unspecified, recorded!.Value.Kind);
        }

        [Theory]
        // 60 fields a second, as NTSC, of which a timecode says whether it drops frames
        [InlineData(false, 0x65, "01:02:03;25")]
        [InlineData(false, 0x25, "01:02:03:25")]
        // of 50 fields a second that bit is of something else
        [InlineData(true, 0x64, "01:02:03:24")]
        public void ParseDv_TellsADropFrameTimecode_OfSixtyFieldsASecondAlone(bool fifty, byte frames, string expected)
        {
            byte[] frame = DvFrame(fifty, subcode: [0x13, frames, 0x03, 0x02, 0x01], blocks: fifty ? 150 * 12 : 150 * 10);

            Assert.Equal(expected, MediaMetadata.ParseDv(frame).Timecode);
        }

        [Theory]
        [InlineData(0x99, 1999)]
        [InlineData(0x75, 1975)]
        [InlineData(0x74, 2074)]
        [InlineData(0x00, 2000)]
        [InlineData(0x26, 2026)]
        public void ParseDv_TakesTheYearOfTwoDigits_ForTheCenturyDVIsOf(byte year, int expected)
        {
            byte[] frame = DvFrame(fifty: true, auxiliary: [0x62, 0xFF, 0x01, 0x01, year]);

            Assert.Equal(new DateTime(expected, 1, 1), MediaMetadata.ParseDv(frame).Recorded);
        }

        [Fact]
        public void ParseDv_OfADateWithoutATime_IsOfMidnight()
        {
            byte[] frame = DvFrame(fifty: true, auxiliary: [0x62, 0xFF, 0x20, 0x05, 0x03]);

            Assert.Equal(new DateTime(2003, 5, 20), MediaMetadata.ParseDv(frame).Recorded);
        }

        [Theory]
        // packs that say nothing, as of a tape recorded without the clock set
        [InlineData(new byte[] { 0x13, 0xFF, 0xFF, 0xFF, 0xFF }, new byte[] { 0x62, 0xFF, 0xFF, 0xFF, 0xFF, 0x63, 0xFF, 0xFF, 0xFF, 0xFF })]
        // digits that aren't, and a time and a date there aren't
        [InlineData(new byte[] { 0x13, 0x0A, 0x03, 0x02, 0x01 }, new byte[] { 0x62, 0xFF, 0x32, 0x05, 0x03, 0x63, 0xFF, 0x01, 0x08, 0x24 })]
        [InlineData(new byte[] { 0x13, 0x01, 0x60, 0x02, 0x01 }, new byte[] { 0x62, 0xFF, 0x20, 0x13, 0x03, 0x63, 0xFF, 0x01, 0x60, 0x11 })]
        // the 31st of a month of 30 days
        [InlineData(new byte[] { 0x13, 0x01, 0x03, 0x02, 0x24 }, new byte[] { 0x62, 0xFF, 0x31, 0x04, 0x03, 0x63, 0xFF, 0x01, 0x08, 0x11 })]
        public void ParseDv_OfPacksThatSayNothingOrNothingRight_TellsNothing(byte[] subcode, byte[] auxiliary)
        {
            var (timecode, recorded) = MediaMetadata.ParseDv(DvFrame(fifty: true, subcode: subcode, auxiliary: auxiliary));

            Assert.Null(timecode);
            Assert.Null(recorded);
        }

        [Fact]
        public void ParseDv_OfWhatIsNotAFrame_TellsNothing()
        {
            Assert.Equal((null, null), MediaMetadata.ParseDv([]));
            Assert.Equal((null, null), MediaMetadata.ParseDv(new byte[79]));
            Assert.Equal((null, null), MediaMetadata.ParseDv(new byte[144000]));
            Assert.Equal((null, null), MediaMetadata.ParseDv(DvFrame(fifty: true)));
            // one cut short in the pack that tells
            Assert.Equal((null, null), MediaMetadata.ParseDv(DvFrame(fifty: true, subcode: [0x13, 0xE3, 0x84, 0x89, 0xC0])[..88]));
        }

        [Fact]
        public void ParseDv_ReadsThePacksWhereverTheyAreInTheirBlocks()
        {
            byte[] frame = DvFrame(fifty: true);

            // the last of the 6 packs of the second subcode block, and the last of the 15 of an auxiliary one
            new byte[] { 0x13, 0x10, 0x20, 0x30, 0x12 }.CopyTo(frame, (2 * 80) + 6 + (5 * 8));
            new byte[] { 0x62, 0xFF, 0x09, 0x12, 0x98 }.CopyTo(frame, (4 * 80) + 3 + (14 * 5));

            var (timecode, recorded) = MediaMetadata.ParseDv(frame);

            Assert.Equal("12:30:20:10", timecode);
            Assert.Equal(new DateTime(1998, 12, 9), recorded);
        }
    }
}
