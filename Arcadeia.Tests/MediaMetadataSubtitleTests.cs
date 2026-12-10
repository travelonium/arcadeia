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

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests which files beside a video are taken for its subtitles, and what's read of their names.
    /// </summary>
    public class MediaMetadataSubtitleTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "arcadeia-subtitles-" + Guid.NewGuid().ToString("N"));

        public MediaMetadataSubtitleTests()
        {
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            Directory.Delete(_folder, true);
            GC.SuppressFinalize(this);
        }

        // the video of the name given in a folder of the other files given, of which its subtitles are found
        private List<Models.SubtitleStream> Find(string video, params string[] files)
        {
            foreach (var file in files.Append(video)) File.WriteAllText(Path.Combine(_folder, file), "");

            return MediaMetadata.FindSubtitles(Path.Combine(_folder, video));
        }

        [Fact]
        public void FindSubtitles_FindsTheFilesOfTheNameOfTheVideo()
        {
            var subtitles = Find("movie.mp4", "movie.srt", "movie.en.vtt", "movie.mp4.sv.forced.srt", "movie.ass", "other.srt", "movie.jpg", "movies.srt");

            Assert.Equal(["movie.ass", "movie.en.vtt", "movie.mp4.sv.forced.srt", "movie.srt"], subtitles.Select(subtitle => subtitle.File));
            Assert.Equal(["ass", "webvtt", "subrip", "subrip"], subtitles.Select(subtitle => subtitle.Codec));
            Assert.Equal("en", subtitles[1].Language);
            Assert.Equal("sv", subtitles[2].Language);
            Assert.True(subtitles[2].Forced);
            Assert.False(subtitles[1].Forced);
            Assert.Null(subtitles[3].Language);
        }

        [Fact]
        public void FindSubtitles_ReadsTheLanguagesAndTheTitlesOfTheNames()
        {
            var subtitles = Find("Film.mkv", "Film.pt-BR.srt", "Film.eng.sdh.srt", "Film.English.default.srt", "Film.SDH.srt");

            var byFile = subtitles.ToDictionary(subtitle => subtitle.File!);
            Assert.Equal("pt-BR", byFile["Film.pt-BR.srt"].Language);
            Assert.Equal("eng", byFile["Film.eng.sdh.srt"].Language);
            Assert.Equal("sdh", byFile["Film.eng.sdh.srt"].Title);
            Assert.Null(byFile["Film.English.default.srt"].Language);
            Assert.Equal("English", byFile["Film.English.default.srt"].Title);
            Assert.True(byFile["Film.English.default.srt"].Default);
            Assert.Null(byFile["Film.SDH.srt"].Language);
            Assert.Equal("SDH", byFile["Film.SDH.srt"].Title);
        }

        [Fact]
        public void FindSubtitles_LeavesTheSubtitlesOfAVideoOfALongerNameToIt()
        {
            var subtitles = Find("movie.mp4", "movie.part2.mp4", "movie.part2.srt", "movie.part2.en.srt", "movie.en.srt");

            Assert.Equal(["movie.en.srt"], subtitles.Select(subtitle => subtitle.File));
            Assert.Equal(["movie.part2.en.srt", "movie.part2.srt"], MediaMetadata.FindSubtitles(Path.Combine(_folder, "movie.part2.mp4")).Select(subtitle => subtitle.File));
        }

        [Fact]
        public void FindSubtitles_ListsAVobSubOnceOfItsIndex()
        {
            var subtitles = Find("movie.avi", "movie.idx", "movie.sub", "movie.fr.sub");

            Assert.Equal(["movie.fr.sub", "movie.idx"], subtitles.Select(subtitle => subtitle.File));
            Assert.Equal("dvd_subtitle", subtitles[1].Codec);
        }

        [Fact]
        public void FindSubtitles_OfAVideoWithoutAny_FindsNone()
        {
            Assert.Empty(Find("alone.mp4", "other.srt"));
            Assert.Empty(MediaMetadata.FindSubtitles(Path.Combine(_folder, "missing", "movie.mp4")));
        }
    

        [Fact]
        public void FindPlayableSubtitles_LeavesOutTheOnesOfPictures()
        {
            var subtitles = Find("movie.mkv", "movie.idx", "movie.sub", "movie.sup", "movie.en.srt");
            var playable = MediaMetadata.FindPlayableSubtitles(Path.Combine(_folder, "movie.mkv"));

            Assert.Equal(3, subtitles.Count);
            Assert.Equal(["movie.en.srt"], playable.Select(subtitle => subtitle.File));
        }

        [Fact]
        public void ReadSubtitle_ReadsAWebVttAsItIs()
        {
            Find("movie.mp4");
            File.WriteAllBytes(Path.Combine(_folder, "movie.en.vtt"), [0xEF, 0xBB, 0xBF, .. "WEBVTT\n\n00:00.000 --> 00:01.000\nSmörgås\n"u8.ToArray()]);
            // of the code page of Windows, as Smörgås is written in it
            File.WriteAllBytes(Path.Combine(_folder, "movie.sv.vtt"), [.. "WEBVTT\n\n00:00.000 --> 00:01.000\nSm"u8.ToArray(), 0xF6, .. "rg"u8.ToArray(), 0xE5, .. "s\n"u8.ToArray()]);

            string video = Path.Combine(_folder, "movie.mp4");

            Assert.Equal("WEBVTT\n\n00:00.000 --> 00:01.000\nSmörgås\n", MediaMetadata.ReadSubtitle(video, "movie.en.vtt", "ffmpeg-is-not-needed", 1000));
            Assert.Equal("WEBVTT\n\n00:00.000 --> 00:01.000\nSmörgås\n", MediaMetadata.ReadSubtitle(video, "movie.sv.vtt", "ffmpeg-is-not-needed", 1000));
        }

        [Theory]
        [InlineData("other.vtt")]
        [InlineData("../movie.vtt")]
        [InlineData("movie.idx")]
        [InlineData("movie.mp4")]
        public void ReadSubtitle_ReadsNoFileButTheSubtitlesOfTheVideo(string file)
        {
            Find("movie.mp4", "other.vtt", "movie.idx", "movie.sub");

            Assert.Null(MediaMetadata.ReadSubtitle(Path.Combine(_folder, "movie.mp4"), file, "ffmpeg-is-not-needed", 1000));
        }

        [Fact]
        public void IsUtf8_TellsTheCodePageOfWindowsApart()
        {
            Assert.True(MediaMetadata.IsUtf8("Smörgås"u8.ToArray()));
            Assert.False(MediaMetadata.IsUtf8([0x53, 0x6D, 0xF6, 0x72]));
        }
    }
}
