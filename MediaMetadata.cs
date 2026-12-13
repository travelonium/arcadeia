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
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImageMagick;

namespace Arcadeia
{
   /// <summary>
   /// Reads what a file says of itself for its details, of the file as it is, without the pixels of
   /// a photo being decoded for it. Nothing of it is kept in the index.
   /// </summary>
   public static partial class MediaMetadata
   {
      /// <summary>
      /// Reads the EXIF and the IPTC profiles of a photo.
      /// </summary>
      /// <param name="path">The full path of the photo.</param>
      /// <returns>What the photo says of itself, or nothing when it can't be read.</returns>
      public static Models.PhotoMetadata? ReadPhoto(string path)
      {
         using var image = new MagickImage();

         try
         {
            image.Ping(path);

            // The EXIF of a WebP photo is only read along with its pixels
            if ((image.Format == MagickFormat.WebP) && (image.GetExifProfile() == null))
            {
               image.Read(path);
            }
         }
         catch (MagickException)
         {
            return null;
         }

         var metadata = new Models.PhotoMetadata
         {
            BitDepth = (image.Depth > 0) ? (int)image.Depth : null,
            ColorProfile = IccDescription(image.GetProfile("icc")?.ToByteArray()),
         };

         var exif = image.GetExifProfile();

         if (exif != null) ReadExif(exif, metadata);

         var iptc = image.GetIptcProfile();

         if (iptc != null)
         {
            metadata.Caption ??= Text(iptc.GetValue(IptcTag.Caption)?.Value);
            metadata.Artist ??= Text(iptc.GetValue(IptcTag.Byline)?.Value);
            metadata.Copyright ??= Text(iptc.GetValue(IptcTag.CopyrightNotice)?.Value);

            string[] keywords = [.. iptc.GetAllValues(IptcTag.Keyword).Select(value => Text(value.Value)).OfType<string>().Distinct()];

            if (keywords.Length > 0) metadata.Keywords = keywords;
         }

         return metadata;
      }

      private static void ReadExif(IExifProfile exif, Models.PhotoMetadata metadata)
      {
         // The camera

         metadata.Make = Text(exif.GetValue(ExifTag.Make)?.Value);
         metadata.Model = Text(exif.GetValue(ExifTag.Model)?.Value);
         metadata.Lens = Text(exif.GetValue(ExifTag.LensModel)?.Value);
         metadata.Software = Text(exif.GetValue(ExifTag.Software)?.Value);

         // The exposure

         metadata.Aperture = Number(exif.GetValue(ExifTag.FNumber)?.Value);
         metadata.ExposureTime = Number(exif.GetValue(ExifTag.ExposureTime)?.Value);
         metadata.FocalLength = Number(exif.GetValue(ExifTag.FocalLength)?.Value);
         metadata.ExposureBias = Number(exif.GetValue(ExifTag.ExposureBiasValue)?.Value);

         var iso = exif.GetValue(ExifTag.ISOSpeedRatings)?.Value;
         if ((iso != null) && (iso.Length > 0) && (iso[0] > 0)) metadata.Iso = iso[0];

         var focalLength35mm = exif.GetValue(ExifTag.FocalLengthIn35mmFilm)?.Value;
         if (focalLength35mm > 0) metadata.FocalLength35mm = focalLength35mm;

         var flash = exif.GetValue(ExifTag.Flash)?.Value;
         if (flash.HasValue) metadata.Flash = (flash.Value & 1) == 1;

         metadata.ExposureProgram = exif.GetValue(ExifTag.ExposureProgram)?.Value switch
         {
            1 => "Manual",
            2 => "Program",
            3 => "Aperture priority",
            4 => "Shutter priority",
            5 => "Creative",
            6 => "Action",
            7 => "Portrait",
            8 => "Landscape",
            _ => null,
         };

         metadata.MeteringMode = exif.GetValue(ExifTag.MeteringMode)?.Value switch
         {
            1 => "Average",
            2 => "Center-weighted",
            3 => "Spot",
            4 => "Multi-spot",
            5 => "Pattern",
            6 => "Partial",
            _ => null,
         };

         metadata.WhiteBalance = exif.GetValue(ExifTag.WhiteBalance)?.Value switch
         {
            0 => "Auto",
            1 => "Manual",
            _ => null,
         };

         // The location

         var location = PhotoLocation(exif);

         if (location.Valid)
         {
            (metadata.Latitude, metadata.Longitude) = (location.Latitude, location.Longitude);

            var altitude = Number(exif.GetValue(ExifTag.GPSAltitude)?.Value);
            if (altitude.HasValue) metadata.Altitude = (exif.GetValue(ExifTag.GPSAltitudeRef)?.Value == 1) ? -altitude : altitude;

            var direction = Number(exif.GetValue(ExifTag.GPSImgDirection)?.Value);
            if (direction is >= 0 and <= 360) metadata.Direction = direction;
         }

         metadata.TimeZone = Text(exif.GetValue(ExifTag.OffsetTimeOriginal)?.Value);

         // The image

         metadata.ColorSpace = exif.GetValue(ExifTag.ColorSpace)?.Value switch
         {
            1 => "sRGB",
            2 => "Adobe RGB",
            0xFFFF => "Uncalibrated",
            _ => null,
         };

         // The authoring

         metadata.Artist = Text(exif.GetValue(ExifTag.Artist)?.Value);
         metadata.Copyright = Text(exif.GetValue(ExifTag.Copyright)?.Value);
         metadata.Caption = Text(exif.GetValue(ExifTag.ImageDescription)?.Value);
      }

      /// <summary>
      /// Probes a video for its container, its streams and its chapters.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="executable">The ffprobe to probe it with.</param>
      /// <param name="timeout">How long ffprobe is given, in milliseconds.</param>
      /// <returns>What the video says of itself, or nothing when it can't be probed.</returns>
      public static Models.VideoMetadata? ReadVideo(string path, string executable, int timeout, ILogger? logger = null)
      {
         string[] arguments =
         [
            "-v quiet",
            "-print_format json",
            "-show_format",
            "-show_streams",
            "-show_chapters",
            $"{Tools.Quote(path)}",
         ];

         byte[]? output;

         try
         {
            output = VideoFile.FFmpeg(executable, arguments, timeout, true, logger);
         }
         catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
         {
            logger?.LogWarning("Failed To Probe: {}, Because: {}", path, e.Message);
            return null;
         }

         var metadata = ((output == null) || (output.Length == 0)) ? null : ParseVideo(output);

         if (metadata != null) ReadDv(metadata, path, executable, timeout, logger);

         return metadata;
      }

      /// <summary>
      /// Adds what a DV video says in its frames and ffprobe doesn't tell: its timecode, and when
      /// it was recorded by the clock of the camcorder. Its first frame is copied out of it by
      /// FFmpeg, as it is, and read.
      /// </summary>
      /// <param name="metadata">What ffprobe has told of the video, to add to.</param>
      /// <param name="path">The full path of the video file.</param>
      /// <param name="ffprobe">The ffprobe executable, beside which FFmpeg is.</param>
      private static void ReadDv(Models.VideoMetadata metadata, string path, string ffprobe, int timeout, ILogger? logger)
      {
         if (!string.Equals(metadata.Video.FirstOrDefault()?.Codec, "dvvideo", StringComparison.OrdinalIgnoreCase)) return;
         if ((metadata.Timecode != null) && ((metadata.Recorded ?? metadata.RecordedLocal) != null)) return;

         string executable = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(ffprobe) ?? "", "ffmpeg" + Platform.Extension.Executable);

         string[] arguments =
         [
            "-v error",
            $"-i {Tools.Quote(path)}",
            // The first frame of the video, as it is
            "-map 0:v:0",
            "-c copy",
            "-frames:v 1",
            "-f rawvideo",
            "-",
         ];

         byte[]? frame;

         try
         {
            frame = VideoFile.FFmpeg(executable, arguments, timeout, true, logger);
         }
         catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
         {
            logger?.LogDebug("Failed To Read The First Frame Of: {}, Because: {}", path, e.Message);
            return;
         }

         if (frame == null) return;

         var (timecode, recorded) = ParseDv(frame);

         metadata.Timecode ??= timecode;

         if (metadata.Recorded == null) metadata.RecordedLocal ??= recorded;
      }

      // A DV frame is of blocks of 80 bytes, each of a kind told by the top three bits of its first:
      // the header, the subcode, which has the timecode, the auxiliary of the video, which has when
      // it was recorded, and the audio and the video themselves.
      private const int DvBlockLength = 80;
      private const int DvHeader = 0, DvSubcode = 1, DvVideoAuxiliary = 2;

      // What's said in the subcode and the auxiliary is in packs of 5 bytes, told by their first.
      private const byte DvTimecodePack = 0x13, DvRecordingDatePack = 0x62, DvRecordingTimePack = 0x63;

      /// <summary>
      /// The two digits of a byte of a pack of DV, of which the bits that aren't of them are
      /// masked off, or null when they aren't digits, as of a pack that says nothing (0xFF).
      /// </summary>
      private static int? DvDigits(byte value, byte mask)
      {
         int tens = (value & mask) >> 4, units = value & 0x0F;

         return ((tens > 9) || (units > 9)) ? null : (tens * 10) + units;
      }

      /// <summary>
      /// The timecode of a DV frame, as 00:09:04:23, or 00:09:04;23 of a drop-frame one, and when
      /// it was recorded by the clock of the camcorder, either of which is null when the frame
      /// doesn't say or isn't one.
      /// </summary>
      /// <param name="frame">A DV frame, or the start of one, as it's stored.</param>
      internal static (string? Timecode, DateTime? Recorded) ParseDv(byte[] frame)
      {
         string? timecode = null;
         (int Year, int Month, int Day)? date = null;
         (int Hour, int Minute, int Second)? time = null;

         // 625 lines at 50 fields a second, as PAL, of which a timecode never drops frames
         bool fifty = false;

         for (int offset = 0; offset + DvBlockLength <= frame.Length; offset += DvBlockLength)
         {
            int kind = frame[offset] >> 5;

            if (kind == DvHeader)
            {
               fifty = (frame[offset + 3] & 0x80) != 0;
               continue;
            }

            // The subcode has 6 packs each after 3 bytes of its own, and the auxiliary 15 in a row
            (int count, int first, int step) = kind switch
            {
               DvSubcode => (6, 6, 8),
               DvVideoAuxiliary => (15, 3, 5),
               _ => (0, 0, 0),
            };

            for (int index = 0; index < count; index++)
            {
               var pack = frame.AsSpan(offset + first + (index * step), 5);

               switch (pack[0])
               {
                  case DvTimecodePack when timecode == null:
                  {
                     int? frames = DvDigits(pack[1], 0x3F), seconds = DvDigits(pack[2], 0x7F), minutes = DvDigits(pack[3], 0x7F), hours = DvDigits(pack[4], 0x3F);

                     if ((frames is null) || (seconds is null or > 59) || (minutes is null or > 59) || (hours is null or > 23)) break;

                     bool drop = !fifty && ((pack[1] & 0x40) != 0);

                     timecode = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}{3}{4:00}", hours, minutes, seconds, drop ? ";" : ":", frames);

                     break;
                  }

                  case DvRecordingDatePack when date == null:
                  {
                     int? day = DvDigits(pack[2], 0x3F), month = DvDigits(pack[3], 0x1F), year = DvDigits(pack[4], 0xFF);

                     if ((day is null or < 1 or > 31) || (month is null or < 1 or > 12) || (year is null)) break;

                     // Of two digits: DV is of 1995, so 75 to 99 are of the century before
                     date = (((year >= 75) ? 1900 : 2000) + year.Value, month.Value, day.Value);

                     break;
                  }

                  case DvRecordingTimePack when time == null:
                  {
                     int? seconds = DvDigits(pack[2], 0x7F), minutes = DvDigits(pack[3], 0x7F), hours = DvDigits(pack[4], 0x3F);

                     if ((seconds is null or > 59) || (minutes is null or > 59) || (hours is null or > 23)) break;

                     time = (hours.Value, minutes.Value, seconds.Value);

                     break;
                  }
               }
            }

            if ((timecode != null) && (date != null) && (time != null)) break;
         }

         DateTime? recorded = null;

         if ((date != null) && (date.Value.Day <= DateTime.DaysInMonth(date.Value.Year, date.Value.Month)))
         {
            // By the clock of the camcorder, which says nothing of its time zone
            recorded = new DateTime(date.Value.Year, date.Value.Month, date.Value.Day, time?.Hour ?? 0, time?.Minute ?? 0, time?.Second ?? 0, DateTimeKind.Unspecified);
         }

         return (timecode, recorded);
      }

      // The subtitles of a file of their own, of the extension of each, and of the codec ffprobe
      // would tell it by
      private static readonly Dictionary<string, string> SubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
      {
         [".srt"] = "subrip",
         [".vtt"] = "webvtt",
         [".ass"] = "ass",
         [".ssa"] = "ssa",
         [".idx"] = "dvd_subtitle",
         [".sub"] = "microdvd",
         [".sup"] = "hdmv_pgs_subtitle",
         [".ttml"] = "ttml",
      };

      // The words subtitles are named by that are as short as a language but none
      private static readonly HashSet<string> NoLanguages = new(StringComparer.OrdinalIgnoreCase) { "und", "sdh", "cc", "hi", "hd", "sd", "uhd", "fhd", "dub", "sub" };

      [GeneratedRegex(@"^[a-z]{2,3}(-[a-z0-9]{2,8})*$", RegexOptions.IgnoreCase)]
      private static partial Regex LanguageTag();

      /// <summary>
      /// Finds the subtitles beside a video, the files of the name of the video, with its extension
      /// or without, followed by the language, whether they're forced and anything else they're
      /// named by, such as movie.srt, movie.en.vtt or movie.mp4.sv.forced.srt.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <returns>The subtitles found, in the order of their names.</returns>
      public static List<Models.SubtitleStream> FindSubtitles(string path)
      {
         var subtitles = new List<Models.SubtitleStream>();
         string? folder = Path.GetDirectoryName(path);

         if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return subtitles;

         string name = Path.GetFileName(path);
         string stem = Path.GetFileNameWithoutExtension(path);
         string[] files;

         try
         {
            files = [.. Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>()];
         }
         catch (Exception e) when (e is IOException or UnauthorizedAccessException)
         {
            return subtitles;
         }

         // The names of the other files of the folder, of which a subtitle of a longer one is theirs,
         // such as movie.part2.srt of movie.part2.mp4 rather than of movie.mp4. A file named after
         // the video with its extension, such as movie.mp4.nfo, is of the video itself and takes
         // none of its subtitles, such as movie.mp4.en.srt
         string[] others = [.. files.Where(file => !SubtitleExtensions.ContainsKey(Path.GetExtension(file)) && !file.Equals(name, StringComparison.OrdinalIgnoreCase))
                                    .Select(Path.GetFileNameWithoutExtension).OfType<string>()
                                    .Where(other => (other.Length > stem.Length) && other.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
                                    .Where(other => !other.Equals(name, StringComparison.OrdinalIgnoreCase) && !other.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase))];

         foreach (string file in files.Order(StringComparer.OrdinalIgnoreCase))
         {
            string extension = Path.GetExtension(file);

            if (!SubtitleExtensions.TryGetValue(extension, out string? codec)) continue;

            string whole = Path.GetFileNameWithoutExtension(file);

            if (others.Any(other => whole.Equals(other, StringComparison.OrdinalIgnoreCase) || whole.StartsWith(other + ".", StringComparison.OrdinalIgnoreCase))) continue;

            // A .sub of a .idx is the pictures of the same VobSub, of which the .idx is listed
            if (extension.Equals(".sub", StringComparison.OrdinalIgnoreCase) &&
                files.Contains(Path.ChangeExtension(file, ".idx"), StringComparer.OrdinalIgnoreCase)) continue;

            string rest = Path.GetFileNameWithoutExtension(file);

            // The name of the video with its extension first, as of movie.mp4.srt, then without it
            if (rest.Equals(name, StringComparison.OrdinalIgnoreCase) || rest.Equals(stem, StringComparison.OrdinalIgnoreCase)) rest = "";
            else if (rest.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)) rest = rest[(name.Length + 1)..];
            else if (rest.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)) rest = rest[(stem.Length + 1)..];
            else continue;

            var subtitle = new Models.SubtitleStream { Codec = codec, File = file };
            var title = new List<string>();

            foreach (string token in rest.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
               if (token.Equals("forced", StringComparison.OrdinalIgnoreCase)) subtitle.Forced = true;
               else if (token.Equals("default", StringComparison.OrdinalIgnoreCase)) subtitle.Default = true;
               else if ((subtitle.Language == null) && LanguageTag().IsMatch(token) && !NoLanguages.Contains(token)) subtitle.Language = token;
               else title.Add(token);
            }

            subtitle.Title = (title.Count > 0) ? string.Join(" ", title) : null;
            subtitles.Add(subtitle);
         }

         return subtitles;
      }

      /// <summary>
      /// The subtitles beside a video a player can show, which are all but the ones of pictures,
      /// such as of a VobSub or of a Blu-ray, which can't be made text of, and the ones of TTML,
      /// which FFmpeg writes and doesn't read.
      /// </summary>
      public static List<Models.SubtitleStream> FindPlayableSubtitles(string path)
      {
         return [.. FindSubtitles(path).Where(subtitle => !VideoFile.UnsupportedSubtitleCodecs.Contains(subtitle.Codec))];
      }

      /// <summary>
      /// Reads a subtitle beside a video as WebVTT, converting it of any other format, of the ones
      /// found beside it alone, so that no other file is read of a name given.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="file">The name of the file of the subtitle, as it was found.</param>
      /// <param name="executable">The ffmpeg to convert it with.</param>
      /// <param name="timeout">How long ffmpeg is given, in milliseconds.</param>
      /// <returns>The subtitle in WebVTT, or nothing when it's none of the video or can't be read.</returns>
      public static string? ReadSubtitle(string path, string file, string executable, int timeout, ILogger? logger = null)
      {
         var subtitle = FindPlayableSubtitles(path).FirstOrDefault(subtitle => subtitle.File == file);
         string? folder = Path.GetDirectoryName(path);

         if ((subtitle == null) || (folder == null)) return null;

         string full = Path.Combine(folder, file);

         // A subtitle is a real file beside its video, never a link or a name that reaches out of the
         // video's own folder. Follow the links on both and keep only what stays inside it.
         var resolved = LibraryPaths.ResolveLinks(full);
         var within = LibraryPaths.ResolveLinks(folder);

         if (resolved is null || within is null || !LibraryPaths.IsWithin(resolved, within)) return null;

         byte[] bytes;

         try
         {
            bytes = File.ReadAllBytes(full);
         }
         catch (Exception e) when (e is IOException or UnauthorizedAccessException)
         {
            return null;
         }

         // Subtitles are often of the code page of Windows rather than of UTF-8, of which ffmpeg
         // drops every line it can't read. One of UTF-16, which starts with a mark of it, ffmpeg
         // reads as it is, and would read twice over if told it's of the code page. One of UTF-32
         // it can't read, whatever it's told, unless it's a WebVTT, which is read here
         Encoding? marked = MarkedEncoding(bytes);
         bool unicode = (marked != null) || IsUtf8(bytes);

         if (subtitle.Codec == "webvtt")
         {
            if (marked != null) return marked.GetString(bytes).TrimStart('\uFEFF');

            return unicode ? new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF') : Encoding.Latin1.GetString(bytes);
         }

         string[] arguments =
         [
            unicode ? "" : "-sub_charenc CP1252",
            $"-i {Tools.Quote(full)}",
            "-map 0:s:0",
            "-c:s webvtt",
            "-f webvtt",
            "-y",
            "-",
         ];

         byte[]? output;

         try
         {
            output = VideoFile.FFmpeg(executable, arguments, timeout, true, logger);
         }
         catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
         {
            logger?.LogWarning("Failed To Convert Subtitle: {}, Because: {}", full, e.Message);
            return null;
         }

         return ((output == null) || (output.Length == 0)) ? null : Encoding.UTF8.GetString(output);
      }

      /// <summary>
      /// The encoding a text says it's of with the byte order mark it starts with, of UTF-16 or
      /// UTF-32 of either order, or nothing when it starts with none of them.
      /// </summary>
      internal static Encoding? MarkedEncoding(byte[] bytes)
      {
         static bool Starts(byte[] bytes, params byte[] mark) => bytes.Length >= mark.Length && bytes.AsSpan(0, mark.Length).SequenceEqual(mark);

         // The mark of UTF-32 of the little end first starts as that of UTF-16 does
         if (Starts(bytes, 0xFF, 0xFE, 0x00, 0x00)) return new UTF32Encoding(false, true);
         if (Starts(bytes, 0x00, 0x00, 0xFE, 0xFF)) return new UTF32Encoding(true, true);
         if (Starts(bytes, 0xFF, 0xFE)) return new UnicodeEncoding(false, true);
         if (Starts(bytes, 0xFE, 0xFF)) return new UnicodeEncoding(true, true);

         return null;
      }

      internal static bool IsUtf8(byte[] bytes)
      {
         try
         {
            _ = new UTF8Encoding(false, true).GetString(bytes);
            return true;
         }
         catch (DecoderFallbackException)
         {
            return false;
         }
      }

      /// <summary>
      /// Reads what ffprobe has said of a video, in JSON, leaving out the cover art a video may
      /// have, which ffprobe takes for a stream of video too.
      /// </summary>
      internal static Models.VideoMetadata? ParseVideo(byte[] json)
      {
         JsonElement root;

         try
         {
            root = JsonDocument.Parse(json).RootElement;
         }
         catch (JsonException)
         {
            return null;
         }

         if (root.ValueKind != JsonValueKind.Object) return null;

         var metadata = new Models.VideoMetadata();
         var format = Property(root, "format");
         var tags = Tags(format);

         metadata.Format = String(format, "format_long_name") ?? String(format, "format_name");
         metadata.Bitrate = Long(format, "bit_rate");
         metadata.Encoder = Tag(tags, "encoder");

         // The camera, of the tags of an iPhone or of the ones of an Android phone

         metadata.Make = Tag(tags, "com.apple.quicktime.make") ?? Tag(tags, "com.android.manufacturer") ?? Tag(tags, "make");
         metadata.Model = Tag(tags, "com.apple.quicktime.model") ?? Tag(tags, "com.android.model") ?? Tag(tags, "model");
         metadata.Software = Tag(tags, "com.apple.quicktime.software") ?? Tag(tags, "com.android.version");

         var location = TagLocation(tags);

         if (location != null)
         {
            (metadata.Latitude, metadata.Longitude, metadata.Altitude) = location.Value;
         }

         // The date of an iPhone is in the local time with its offset, which the creation time
         // in UTC of any other has lost. The creation time is only of when it was recorded when
         // it's of a camera, as it's of when it was encoded of a video downloaded or converted.
         metadata.Recorded = Date(Tag(tags, "com.apple.quicktime.creationdate")) ??
                             (((metadata.Make ?? metadata.Model) != null) ? Date(Tag(tags, "creation_time")) : null);

         metadata.Timecode = Tag(tags, "timecode");

         foreach (var stream in Property(root, "streams") is { ValueKind: JsonValueKind.Array } streams ? streams.EnumerateArray() : Enumerable.Empty<JsonElement>())
         {
            var streamTags = Tags(stream);
            var disposition = Property(stream, "disposition");
            bool Flag(string name) => (disposition is { ValueKind: JsonValueKind.Object } value) && value.TryGetProperty(name, out var flag) && (flag.ValueKind == JsonValueKind.Number) && (flag.GetInt32() == 1);

            // A timecode is of a stream of its own, a tmcd one of QuickTime, or of the video one
            metadata.Timecode ??= Tag(streamTags, "timecode");

            switch (String(stream, "codec_type"))
            {
               case "video" when !Flag("attached_pic"):
               {
                  string? pixelFormat = String(stream, "pix_fmt");

                  metadata.Video.Add(new Models.VideoStream
                  {
                     Codec = String(stream, "codec_name"),
                     Profile = Profile(String(stream, "profile")),
                     Width = Long(stream, "width"),
                     Height = Long(stream, "height"),
                     FrameRate = FrameRate(String(stream, "avg_frame_rate")) ?? FrameRate(String(stream, "r_frame_rate")),
                     Bitrate = Long(stream, "bit_rate") ?? Bitrate(Tag(streamTags, "BPS")),
                     BitDepth = BitDepth(pixelFormat, Long(stream, "bits_per_raw_sample")),
                     Chroma = Chroma(pixelFormat),
                     Hdr = Hdr(stream),
                     Rotation = Rotation(stream, streamTags),
                  });

                  break;
               }

               case "audio":
                  metadata.Audio.Add(new Models.AudioStream
                  {
                     Codec = String(stream, "codec_name"),
                     Profile = Profile(String(stream, "profile")),
                     Channels = (int?)Long(stream, "channels"),
                     ChannelLayout = String(stream, "channel_layout"),
                     SampleRate = (int?)Long(stream, "sample_rate"),
                     Bitrate = Long(stream, "bit_rate") ?? Bitrate(Tag(streamTags, "BPS")),
                     Language = Language(Tag(streamTags, "language")),
                     Title = Tag(streamTags, "title") ?? Tag(streamTags, "name") ?? Handler(Tag(streamTags, "handler_name")),
                     Default = Flag("default"),
                  });

                  break;

               case "subtitle":
                  metadata.Subtitles.Add(new Models.SubtitleStream
                  {
                     Codec = String(stream, "codec_name"),
                     Language = Language(Tag(streamTags, "language")),
                     Title = Tag(streamTags, "title"),
                     Default = Flag("default"),
                     Forced = Flag("forced"),
                  });

                  break;
            }
         }

         foreach (var chapter in Property(root, "chapters") is { ValueKind: JsonValueKind.Array } chapters ? chapters.EnumerateArray() : Enumerable.Empty<JsonElement>())
         {
            double? start = Double(chapter, "start_time");

            if (!start.HasValue) continue;

            metadata.Chapters.Add(new Models.Chapter
            {
               Start = start.Value,
               End = Double(chapter, "end_time"),
               Title = Tag(Tags(chapter), "title"),
            });
         }

         return metadata;
      }

      /// <summary>
      /// The name of the handler of a stream of an MP4, which some muxers name a track by, but for
      /// the ones they write of each stream of their own, which say nothing of it.
      /// </summary>
      internal static string? Handler(string? name)
      {
         if (name == null) return null;

         return (name.Contains("Handler", StringComparison.OrdinalIgnoreCase) ||
                 name.StartsWith("Core Media", StringComparison.OrdinalIgnoreCase) ||
                 name.StartsWith("ISO Media", StringComparison.OrdinalIgnoreCase) ||
                 name.StartsWith("Mainconcept", StringComparison.OrdinalIgnoreCase) ||
                 name.StartsWith("Apple", StringComparison.OrdinalIgnoreCase) ||
                 name.StartsWith("GoPro", StringComparison.OrdinalIgnoreCase)) ? null : name;
      }

      private static JsonElement? Property(JsonElement? element, string name)
      {
         if ((element is not { ValueKind: JsonValueKind.Object } value) || !value.TryGetProperty(name, out var property)) return null;

         return property;
      }

      private static JsonElement? Tags(JsonElement? element) => Property(element, "tags");

      private static string? String(JsonElement? element, string name)
      {
         return (Property(element, name) is { } property) ? property.ValueKind switch
         {
            JsonValueKind.String => Text(property.GetString()),
            JsonValueKind.Number => property.GetRawText(),
            _ => null,
         } : null;
      }

      // A tag of a name of any case, as muxers write them in either
      private static string? Tag(JsonElement? tags, string name)
      {
         if (tags is not { ValueKind: JsonValueKind.Object } value) return null;

         foreach (var property in value.EnumerateObject())
         {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (property.Value.ValueKind == JsonValueKind.String))
            {
               return Text(property.Value.GetString());
            }
         }

         return null;
      }

      private static long? Long(JsonElement? element, string name)
      {
         return long.TryParse(String(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) && (value > 0) ? value : null;
      }

      // The bitrate of a stream of a Matroska, which is of a tag of its own rather than of the stream
      private static long? Bitrate(string? value)
      {
         return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bitrate) && (bitrate > 0) ? bitrate : null;
      }

      private static double? Double(JsonElement? element, string name)
      {
         return double.TryParse(String(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;
      }

      private static string? Profile(string? profile) => (profile == null || profile.Equals("unknown", StringComparison.OrdinalIgnoreCase)) ? null : profile;

      // An undetermined language is none
      private static string? Language(string? language) => (language == null || language.Equals("und", StringComparison.OrdinalIgnoreCase)) ? null : language;

      /// <summary>
      /// A frame rate of the fraction ffprobe writes it as, such as 30000/1001.
      /// </summary>
      internal static double? FrameRate(string? value)
      {
         if (value == null) return null;

         var parts = value.Split('/');

         if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double numerator)) return null;

         double denominator = 1;

         if ((parts.Length == 2) && !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out denominator)) return null;

         return ((numerator > 0) && (denominator > 0)) ? numerator / denominator : null;
      }

      [GeneratedRegex(@"p(\d{2})(le|be)?$")]
      private static partial Regex DeepPixelFormat();

      /// <summary>
      /// The bits of each color of a pixel, of the pixel format, such as yuv420p10le, as ffprobe
      /// leaves the bits of the raw samples out for most.
      /// </summary>
      internal static int? BitDepth(string? pixelFormat, long? bitsPerRawSample)
      {
         if (bitsPerRawSample is > 0 and <= 32) return (int)bitsPerRawSample;
         if (pixelFormat == null) return null;

         var match = DeepPixelFormat().Match(pixelFormat);

         if (match.Success) return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);

         return pixelFormat.StartsWith("yuv", StringComparison.OrdinalIgnoreCase) || pixelFormat.StartsWith("nv12", StringComparison.OrdinalIgnoreCase) ? 8 : null;
      }

      internal static string? Chroma(string? pixelFormat)
      {
         if (pixelFormat == null) return null;
         if (pixelFormat.StartsWith("yuv420", StringComparison.OrdinalIgnoreCase) || pixelFormat.StartsWith("yuvj420", StringComparison.OrdinalIgnoreCase) || pixelFormat.StartsWith("nv12") || pixelFormat.StartsWith("p010")) return "4:2:0";
         if (pixelFormat.StartsWith("yuv422", StringComparison.OrdinalIgnoreCase) || pixelFormat.StartsWith("yuvj422", StringComparison.OrdinalIgnoreCase)) return "4:2:2";
         if (pixelFormat.StartsWith("yuv444", StringComparison.OrdinalIgnoreCase) || pixelFormat.StartsWith("yuvj444", StringComparison.OrdinalIgnoreCase)) return "4:4:4";

         return null;
      }

      private static IEnumerable<JsonElement> SideData(JsonElement stream)
      {
         return (Property(stream, "side_data_list") is { ValueKind: JsonValueKind.Array } list) ? list.EnumerateArray() : [];
      }

      /// <summary>
      /// The kind of HDR of a stream: Dolby Vision of its configuration, or HDR10 or HLG of the
      /// transfer of its colors.
      /// </summary>
      private static string? Hdr(JsonElement stream)
      {
         if (SideData(stream).Any(data => String(data, "side_data_type")?.Contains("DOVI", StringComparison.OrdinalIgnoreCase) == true)) return "Dolby Vision";

         return String(stream, "color_transfer") switch
         {
            "smpte2084" => "HDR10",
            "arib-std-b67" => "HLG",
            _ => null,
         };
      }

      /// <summary>
      /// How far a video is turned to be shown upright, clockwise in degrees, of its display
      /// matrix or of the rotate tag of the older ffprobe.
      /// </summary>
      private static int? Rotation(JsonElement stream, JsonElement? tags)
      {
         double? rotation = SideData(stream).Select(data => Double(data, "rotation")).FirstOrDefault(value => value.HasValue);

         // The display matrix turns it the other way round from the tag
         if (rotation.HasValue) rotation = -rotation.Value;
         else if (double.TryParse(Tag(tags, "rotate"), NumberStyles.Float, CultureInfo.InvariantCulture, out double tag)) rotation = tag;

         if (!rotation.HasValue) return null;

         int degrees = (((int)Math.Round(rotation.Value) % 360) + 360) % 360;

         return (degrees == 0) ? null : degrees;
      }

      [GeneratedRegex(@"^([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)?")]
      private static partial Regex Iso6709();

      /// <summary>
      /// Where a photo was taken by its EXIF profile, in degrees, the south and the west being
      /// negative. A location is a pair of coordinates, and one alone is taken for none.
      /// </summary>
      internal static LocationType PhotoLocation(IExifProfile? exif)
      {
         if (exif == null) return new LocationType();

         var latitude = Coordinate(exif.GetValue(ExifTag.GPSLatitude)?.Value, Text(exif.GetValue(ExifTag.GPSLatitudeRef)?.Value), "N", "S", 90);
         var longitude = Coordinate(exif.GetValue(ExifTag.GPSLongitude)?.Value, Text(exif.GetValue(ExifTag.GPSLongitudeRef)?.Value), "E", "W", 180);

         return new LocationType(latitude, longitude);
      }

      /// <summary>
      /// Where a video was recorded by the tags of its container, of the one of an iPhone or of
      /// the one of an Android phone.
      /// </summary>
      private static (double Latitude, double Longitude, double? Altitude)? TagLocation(JsonElement? tags)
      {
         return Location(Tag(tags, "com.apple.quicktime.location.ISO6709") ?? Tag(tags, "location") ?? Tag(tags, "location-eng"));
      }

      /// <summary>
      /// Where a video was recorded by what ffprobe says of it, which has the tags of its container
      /// when it was asked to show the format.
      /// </summary>
      /// <param name="root">What ffprobe has written, as JSON.</param>
      internal static LocationType VideoLocation(JsonElement root)
      {
         if (root.ValueKind != JsonValueKind.Object) return new LocationType();

         var location = TagLocation(Tags(Property(root, "format")));

         return (location != null) ? new LocationType(location.Value.Latitude, location.Value.Longitude) : new LocationType();
      }

      /// <summary>
      /// A location of the ISO 6709 it's written in by phones, such as +59.3293+018.0686+012.345/,
      /// of degrees and of meters.
      /// </summary>
      internal static (double Latitude, double Longitude, double? Altitude)? Location(string? value)
      {
         if (value == null) return null;

         var match = Iso6709().Match(value);

         if (!match.Success) return null;

         double latitude = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
         double longitude = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);

         if ((Math.Abs(latitude) > 90) || (Math.Abs(longitude) > 180)) return null;

         double? altitude = match.Groups[3].Success ? double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : null;

         return (latitude, longitude, altitude);
      }

      /// <summary>
      /// A date of a tag, such as 2026-06-01T14:30:00+0200 of an iPhone or 2026-06-01T12:30:00.000000Z
      /// of any other, which is taken for UTC when it has no offset.
      /// </summary>
      internal static DateTimeOffset? Date(string? value)
      {
         if (value == null) return null;

         // The offset of an iPhone has no colon, which isn't read without one
         value = Regex.Replace(value, @"([+-]\d{2})(\d{2})$", "$1:$2");

         if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return null;

         // A camera of no clock writes the epoch, of either 1904 of QuickTime or of 1970
         return (date.Year <= 1970) ? null : date;
      }

      /// <summary>
      /// A text of a profile without the nulls and the spaces it's often padded with, or nothing when
      /// that's all there is to it.
      /// </summary>
      internal static string? Text(string? value)
      {
         value = value?.Trim('\0', ' ', '\t', '\r', '\n');

         return string.IsNullOrEmpty(value) ? null : value;
      }

      /// <summary>
      /// The name of an ICC profile, which Display P3 of a phone is written in a version of ICC that
      /// ImageMagick doesn't read it of, as a localized text rather than a plain one.
      /// </summary>
      /// <param name="profile">The ICC profile.</param>
      /// <returns>The name in its first language, or nothing when it has none or can't be read.</returns>
      internal static string? IccDescription(byte[]? profile)
      {
         if ((profile == null) || (profile.Length < 132)) return null;

         static uint UInt32(byte[] data, int offset) => (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
         static string Signature(byte[] data, int offset) => System.Text.Encoding.ASCII.GetString(data, offset, 4);

         try
         {
            uint count = UInt32(profile, 128);

            for (int index = 0; (index < count) && (132 + index * 12 + 12 <= profile.Length); index++)
            {
               int entry = 132 + index * 12;

               if (Signature(profile, entry) != "desc") continue;

               long start = UInt32(profile, entry + 4);
               long size = UInt32(profile, entry + 8);

               if ((size < 12) || (start + size > profile.Length)) return null;

               switch (Signature(profile, (int)start))
               {
                  // version 2: the length of the text, with its null, followed by the text in ASCII
                  case "desc":
                  {
                     long length = UInt32(profile, (int)start + 8);
                     if ((length <= 0) || (12 + length > size)) return null;
                     return Text(System.Text.Encoding.ASCII.GetString(profile, (int)start + 12, (int)length));
                  }

                  // version 4: the records of each language, each of a text in UTF-16 of its own
                  case "mluc":
                  {
                     if ((size < 28) || (UInt32(profile, (int)start + 8) == 0)) return null;
                     long length = UInt32(profile, (int)start + 20);
                     long offset = UInt32(profile, (int)start + 24);
                     if ((length <= 0) || (offset + length > size)) return null;
                     return Text(System.Text.Encoding.BigEndianUnicode.GetString(profile, (int)(start + offset), (int)length));
                  }

                  default:
                     return null;
               }
            }
         }
         catch (ArgumentException)
         {
         }

         return null;
      }

      internal static double? Number(Rational? value)
      {
         if (!value.HasValue || (value.Value.Denominator == 0)) return null;

         return (double)value.Value.Numerator / value.Value.Denominator;
      }

      internal static double? Number(SignedRational? value)
      {
         if (!value.HasValue || (value.Value.Denominator == 0)) return null;

         return (double)value.Value.Numerator / value.Value.Denominator;
      }

      /// <summary>
      /// A coordinate in degrees of the degrees, the minutes and the seconds it's written in, and
      /// the reference to the side of the equator or of the meridian it's on, which is negative
      /// for the south and the west.
      /// </summary>
      internal static double? Coordinate(Rational[]? value, string? reference, string positive, string negative, double limit)
      {
         if ((value == null) || (value.Length != 3) || (reference == null)) return null;
         if (value.Any(part => part.Denominator == 0)) return null;

         double degrees = Number(value[0])!.Value + Number(value[1])!.Value / 60 + Number(value[2])!.Value / 3600;

         if (degrees > limit) return null;

         if (reference.Equals(positive, StringComparison.OrdinalIgnoreCase)) return degrees;
         if (reference.Equals(negative, StringComparison.OrdinalIgnoreCase)) return -degrees;

         return null;
      }
   }
}
