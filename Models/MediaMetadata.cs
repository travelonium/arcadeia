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

namespace Arcadeia.Models
{
   /// <summary>
   /// What a file says of itself beyond what's indexed of it, read of the file when its details are
   /// shown. Only the part of the kind of the file is set.
   /// </summary>
   public class MediaMetadata
   {
      public PhotoMetadata? Photo { get; set; }

      public VideoMetadata? Video { get; set; }
   }

   /// <summary>
   /// What the EXIF and the IPTC profiles of a photo say of it, of which anything may be missing.
   /// </summary>
   public class PhotoMetadata
   {
      // The camera
      public string? Make { get; set; }
      public string? Model { get; set; }
      public string? Lens { get; set; }
      public string? Software { get; set; }

      // The exposure
      public double? Aperture { get; set; }
      public double? ExposureTime { get; set; }
      public int? Iso { get; set; }
      public double? FocalLength { get; set; }
      public int? FocalLength35mm { get; set; }
      public double? ExposureBias { get; set; }
      public bool? Flash { get; set; }
      public string? ExposureProgram { get; set; }
      public string? MeteringMode { get; set; }
      public string? WhiteBalance { get; set; }

      // The location, in degrees, the south and the west being negative, and the altitude in meters
      public double? Latitude { get; set; }
      public double? Longitude { get; set; }
      public double? Altitude { get; set; }
      public double? Direction { get; set; }

      // The place the location is named after, see MediaPlaces
      public string? City { get; set; }
      public string? Region { get; set; }
      public string? Country { get; set; }

      // The offset of the time the photo was taken at from UTC, such as +02:00
      public string? TimeZone { get; set; }

      // The image
      public string? ColorSpace { get; set; }
      public string? ColorProfile { get; set; }
      public int? BitDepth { get; set; }

      // The authoring
      public string? Artist { get; set; }
      public string? Copyright { get; set; }
      public string? Caption { get; set; }
      public string[]? Keywords { get; set; }
   }

   /// <summary>
   /// What ffprobe says of a video, of its container, its streams and its chapters, of which
   /// anything may be missing.
   /// </summary>
   public class VideoMetadata
   {
      // The container
      public string? Format { get; set; }
      public long? Bitrate { get; set; }
      public string? Encoder { get; set; }
      public string? Timecode { get; set; }

      // When it was recorded, of the local time of the camera with its offset when it's known
      public DateTimeOffset? Recorded { get; set; }

      // When it was recorded by the clock of the camera, where the camera says nothing of its
      // time zone, as a DV camcorder: it's told as it is, of whatever zone it's read in
      public DateTime? RecordedLocal { get; set; }

      // The camera, of the tags a phone writes
      public string? Make { get; set; }
      public string? Model { get; set; }
      public string? Software { get; set; }

      // The location, in degrees, the south and the west being negative, and the altitude in meters
      public double? Latitude { get; set; }
      public double? Longitude { get; set; }
      public double? Altitude { get; set; }

      // The place the location is named after, see MediaPlaces
      public string? City { get; set; }
      public string? Region { get; set; }
      public string? Country { get; set; }

      public List<VideoStream> Video { get; set; } = [];
      public List<AudioStream> Audio { get; set; } = [];
      public List<SubtitleStream> Subtitles { get; set; } = [];
      public List<Chapter> Chapters { get; set; } = [];
   }

   public class VideoStream
   {
      public string? Codec { get; set; }
      public string? Profile { get; set; }
      public long? Width { get; set; }
      public long? Height { get; set; }
      public double? FrameRate { get; set; }
      public long? Bitrate { get; set; }
      public int? BitDepth { get; set; }
      public string? Chroma { get; set; }
      // HDR10, HLG or Dolby Vision
      public string? Hdr { get; set; }
      public int? Rotation { get; set; }
   }

   public class AudioStream
   {
      public string? Codec { get; set; }
      public string? Profile { get; set; }
      public int? Channels { get; set; }
      public string? ChannelLayout { get; set; }
      public int? SampleRate { get; set; }
      public long? Bitrate { get; set; }
      public string? Language { get; set; }
      public string? Title { get; set; }
      public bool Default { get; set; }
   }

   public class SubtitleStream
   {
      public string? Codec { get; set; }
      public string? Language { get; set; }
      public string? Title { get; set; }
      public bool Default { get; set; }
      public bool Forced { get; set; }
      // The name of the file of a subtitle beside the video rather than in it
      public string? File { get; set; }
   }

   /// <summary>
   /// A subtitle stream in a video the player can show, by the index ffprobe gives it among all
   /// the streams of the video, which is the one it's extracted by.
   /// </summary>
   public sealed record SubtitleTrack(int Index, string? Language, string? Title, string Codec, bool Default, bool Forced);

   /// <summary>
   /// Where the speech transcript of a video is at, as its details show it.
   /// </summary>
   /// <param name="Available">Whether the video can be asked to be transcribed: one with subtitles of its own can't.</param>
   /// <param name="State">Whether a transcription of it is idle, queued or running.</param>
   /// <param name="Transcribed">Whether a transcript of its speech is stored.</param>
   /// <param name="Language">The language of the transcript stored, if any.</param>
   /// <param name="Outcome">What came of the last transcription asked for, if it's known: transcribed, noSpeech, noAudio or failed.</param>
   /// <param name="Progress">How far the transcription running is, in percent, or null when none is or it has yet to say, as while the audio is read.</param>
   public sealed record TranscriptStatus(bool Available, string State, bool Transcribed, string? Language, string? Outcome, int? Progress = null);

   public class Chapter
   {
      public double Start { get; set; }
      public double? End { get; set; }
      public string? Title { get; set; }
   }
}
