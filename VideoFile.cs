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
using System.Text.Json;
using System.Diagnostics;
using System.IO.Compression;
using System.Globalization;
using Microsoft.Extensions.Options;
using ImageMagick;
using Arcadeia.Configuration;

namespace Arcadeia
{
   class VideoFile : MediaFile
   {
      #region Constants

      #endregion // Constants

      #region Fields

      /// <summary>
      /// Gets or sets the duration of the video file.
      /// </summary>
      /// <value>
      /// The video file duration.
      /// </value>
      public double? Duration { get; set; }

      private long? _width;
      private long? _height;

      /// <summary>
      /// Gets or sets the resolution of the video file.
      /// </summary>
      /// <value>
      /// The video file resolution.
      /// </value>
      public ResolutionType Resolution
      {
         get => new(_width, _height);

         set
         {
            _width = value.Width;
            _height = value.Height;
         }
      }

      /// <summary>
      /// Gets or sets the full plain-text transcript of the video file's speech, if any.
      /// </summary>
      public string? Transcript { get; set; }

      /// <summary>
      /// Gets or sets the language detected/used while transcribing the video file.
      /// </summary>
      public string? TranscriptLanguage { get; set; }

      /// <summary>
      /// Gets or sets the JSON-serialized, timestamped transcript segments of the video file.
      /// Unused (null) when the video has embedded subtitle streams - see <see cref="Subtitles"/>.
      /// </summary>
      public string? TranscriptSegments { get; set; }

      /// <summary>
      /// Gets or sets the JSON-serialized list of the video file's embedded subtitle streams
      /// (index/language/codec), if any. When present, these are used instead of a whisper.cpp
      /// transcript for playback captions.
      /// </summary>
      public string? Subtitles { get; set; }

      /// <summary>
      /// Gets a tailored MediaContainer model describing a video file.
      /// </summary>
      public override Models.MediaContainer Model
      {
         get
         {
            var model = base.Model;

            model.Duration = Duration;
            model.Width = Resolution.Width;
            model.Height = Resolution.Height;
            model.Transcript = Transcript;
            model.TranscriptLanguage = TranscriptLanguage;
            model.TranscriptSegments = TranscriptSegments;
            model.Subtitles = Subtitles;

            return model;
         }

         set
         {
            if (value == null) return;

            base.Model = value;

            Duration = value.Duration;
            Resolution = new(value.Width, value.Height);
            Transcript = value.Transcript;
            TranscriptLanguage = value.TranscriptLanguage;
            TranscriptSegments = value.TranscriptSegments;
            Subtitles = value.Subtitles;
         }
      }

      #endregion // Fields

      #region Constructors

      public VideoFile(ILogger<MediaContainer> logger,
                       IServiceProvider services,
                       IOptionsMonitor<Settings> settings,
                       IThumbnailsDatabase thumbnailsDatabase,
                       IMediaLibrary mediaLibrary,
                       string? id = null, string? path = null,
                       IProgress<float>? progress = null
      ) : base(logger, services, settings, thumbnailsDatabase, mediaLibrary, id, path, progress)
      {
         // The base class constructor will take care of the entry, its general attributes and its
         // parents and below we'll take care of its specific attributes.

         if (Skipped) return;
      }

      #endregion // Constructors

      #region Video File Operations

      public override void GetFileInfo(string path, long size)
      {
         if (size == 0)
         {
            Duration = null;
            Resolution = new ResolutionType();

            return;
         }

         string? output = null;
         string executable = System.IO.Path.Combine(Settings.CurrentValue.FFmpeg.Path ?? "", "ffprobe" + Platform.Extension.Executable);

         string[] arguments =
         [
            "-v quiet",                      // Suppress output messages
            "-print_format json",            // Set output format to JSON
            "-show_format",                  // Show file format information
            "-show_streams",                 // Show stream information
            "-select_streams v:0",           // Select the first video stream
            $"\"{path}\""                    // Input file path
         ];

         using (Process process = new())
         {
            process.StartInfo = new ProcessStartInfo
            {
               FileName = executable,
               Arguments = string.Join(" ", arguments.Where(x => !string.IsNullOrEmpty(x)).ToArray()),
               CreateNoWindow = true,
               UseShellExecute = false,
               RedirectStandardOutput = true,
               RedirectStandardError = true
            };

            Logger.LogTrace("{FileName} {Arguments}", process.StartInfo.FileName, process.StartInfo.Arguments);

            process.Start();

            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            output = process.StandardOutput.ReadToEnd();

            process.WaitForExit(Settings.CurrentValue.FFmpeg.TimeoutMilliseconds);

            if (!process.HasExited || process.ExitCode != 0)
            {
               if (!process.HasExited)
               {
                  Logger.LogWarning("FFprobe Execution Timeout: {FileName} {Arguments}\n{Result}",
                                    process.StartInfo.FileName, process.StartInfo.Arguments, errorTask.Result);
                  process.Kill();
               }
               else
               {
                  Logger.LogWarning("FFprobe Execution Failed: {FileName} {Arguments}\n{Result}",
                                    process.StartInfo.FileName, process.StartInfo.Arguments, errorTask.Result);
               }
            }
         }

         var fileInfo = JsonDocument.Parse(output).RootElement;

         /*--------------------------------------------------------------------------------
                                           DURATION
         --------------------------------------------------------------------------------*/

         try
         {
            var duration = fileInfo.GetProperty("format").GetProperty("duration").GetString();

            if (!string.IsNullOrEmpty(duration))
            {
               Duration = double.Parse(duration, CultureInfo.InvariantCulture);
            }
            else
            {
               Logger.LogDebug("Duration Property Missing Or Null For: {}", FullPath);
            }
         }
         catch (Exception e)
         {
            Logger.LogDebug("Failed To Retrieve Duration For: {}, Because: {}", FullPath, e.Message);
         }

         /*--------------------------------------------------------------------------------
                                           RESOLUTION
         --------------------------------------------------------------------------------*/

         try
         {
            Resolution = new ResolutionType(string.Format("{0}x{1}",
                                            fileInfo.GetProperty("streams")[0].GetProperty("width").GetUInt32(),
                                            fileInfo.GetProperty("streams")[0].GetProperty("height").GetUInt32()));
         }
         catch (Exception e)
         {
            Logger.LogDebug("Failed To Retrieve Resolution For: {}, Because: {}", FullPath, e.Message);
         }
      }

      public static byte[]? FFmpeg(string executable, string[] arguments, int timeout, bool output = false, ILogger? logger = null)
      {
         using Process process = new()
         {
            StartInfo = new ProcessStartInfo
            {
               FileName = executable,
               Arguments = string.Join(" ", arguments.Where(x => !string.IsNullOrEmpty(x)).ToArray()),
               RedirectStandardOutput = output,
               RedirectStandardError = true,
               UseShellExecute = false,
               CreateNoWindow = true
            }
         };

         logger?.LogTrace("{FileName} {Arguments}", process.StartInfo.FileName, process.StartInfo.Arguments);

         process.Start();
         Task<string> errorTask = process.StandardError.ReadToEndAsync();

         // Standard output must be drained concurrently, not after WaitForExit(): once the child's
         // output exceeds the OS pipe buffer (a few tens of KB), it blocks on write() until someone
         // reads the pipe, which would otherwise deadlock here until the timeout fires. This only
         // showed up once a caller (audio extraction) started producing output larger than a single
         // small thumbnail frame.
         Task<MemoryStream>? outputTask = output ? Task.Run(async () =>
         {
            var memoryStream = new MemoryStream();

            try
            {
               await process.StandardOutput.BaseStream.CopyToAsync(memoryStream);
            }
            catch
            {
               // The process may have been killed due to a timeout, closing the pipe mid-read.
            }

            return memoryStream;
         }) : null;

         if (!process.WaitForExit(timeout))
         {
            logger?.LogWarning("FFmpeg Execution Timeout: {FileName} {Arguments}", process.StartInfo.FileName, process.StartInfo.Arguments);
            process.Kill(true);
            return null;
         }

         string error = errorTask.GetAwaiter().GetResult();

         if (process.ExitCode != 0)
         {
            logger?.LogWarning("FFmpeg Execution Failed: {FileName} {Arguments}\n{Error}", process.StartInfo.FileName, process.StartInfo.Arguments, error);
            return null;
         }

         if (outputTask != null)
         {
            using var memoryStream = outputTask.GetAwaiter().GetResult();
            return memoryStream.ToArray();
         }

         return null;
      }

      /// <summary>
      /// Overrides the GenerateFingerprint() method of the MediaFile generating the fingerprint of
      /// the video file from the thumbnails taken of it at even steps through its length, so the
      /// video itself isn't read for it.
      /// </summary>
      public override bool GenerateFingerprint(bool force = false)
      {
         if (!force && Fingerprint is not null) return Fingerprint != MediaFingerprint.None;

         List<byte[]> frames = [];

         try
         {
            int count = Thumbnails?.Count ?? 0;

            // Left as never tried as long as the video hasn't all of its thumbnails, so it's tried
            // again once it has and isn't told by the few it had when some couldn't be taken.
            if ((count == 0) || (count < CountFrames(Settings.CurrentValue.Thumbnails.Video.Values, Duration ?? 0.0)))
            {
               Fingerprint = null;

               return false;
            }

            for (int index = 0; index < count; index++)
            {
               byte[]? frame = Thumbnails?[index];

               if (frame is { Length: > 0 }) frames.Add(frame);
            }

            Fingerprint = MediaFingerprint.Calculate(frames);
         }
         catch (Exception e)
         {
            Logger.LogDebug("Fingerprint Generation Failed For: {}, Because: {}", FullPath, e.Message);

            Fingerprint = MediaFingerprint.None;
         }

         return (Fingerprint is not null) && (Fingerprint != MediaFingerprint.None);
      }

      private byte[]? GenerateThumbnail(string path, int position, int width, int height, bool crop)
      {
         string executable = System.IO.Path.Combine(Settings.CurrentValue.FFmpeg.Path ?? "", $"ffmpeg{Platform.Extension.Executable}");

         string[] arguments =
         [
            // Seek to the specified position
            $"-ss {position}",
            // Input file
            $"-i \"{path}\"",
            // Overwrite output files
            "-y",
            // Select I-frames and set scale
            $"-vf select=\"eq(pict_type\\,I)+not(mod(n\\,10)),scale={width}:{height}" +
            // Add cropping if requested
            (crop ? (height > 0 ? $",crop=iw:'min({height},ih)'\"" : $",crop=iw:'min(iw/16*9,ih)'\"") : "\""),
            // Output only one frame
            "-frames:v 1",
            // Output format: image
            "-f image2",
            // Output to stdout
            "-",
         ];

         return FFmpeg(executable, arguments, Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, Logger);
      }

      /// <summary>
      /// Overrides the GenerateThumbnails() method of the MediaFile generating thumbnails for the
      /// video file.
      /// </summary>
      /// <returns>The count of successfully generated thumbnails.</returns>
      /// <summary>
      /// Counts the thumbnails generated for the supplied thumbnail settings and video duration,
      /// which must match the iterations of the generation loop for the reported progress not to
      /// exceed 1.
      /// </summary>
      internal static int CountThumbnails(IEnumerable<ThumbnailSettings> thumbnails, double duration)
      {
         return thumbnails.Sum(item => Math.Max(1, Math.Min(item.Count, (int)Math.Floor(duration))));
      }

      /// <summary>
      /// Counts the thumbnails taken at even steps through a video of the given duration for the
      /// supplied thumbnail settings, which are the frames its fingerprint is made of.
      /// </summary>
      internal static int CountFrames(IEnumerable<ThumbnailSettings> thumbnails, double duration)
      {
         return thumbnails.Where(item => !item.Sprite && (item.Count >= 1)).Select(item => Math.Min(item.Count, (int)Math.Floor(duration))).DefaultIfEmpty(0).Max();
      }

      public override int GenerateThumbnails(bool force = false)
      {
         int thumbnails = 0, total = 0, generated = 0;
         string[] nullColumns = Thumbnails?.NullColumns ?? [];

         // Make sure the video file is valid and not corrupted or empty.
         if ((Size == 0) || (Resolution.Height == 0) || (Resolution.Width == 0))
         {
            return thumbnails;
         }

         // TODO: Improve the thumbnail generation by generating a .webm file:
         //       ffmpeg -i happy-birthday.mp4 -vf select="eq(pict_type\,I),scale=720:-1,fps=1/5" -f image2pipe - | ffmpeg -f image2pipe -r 1 -c:v mjpeg -i - -c:v libvpx-vp9 -b:v 0 -crf 20 test.webm

         /*----------------------------------------------------------------------------------
                                         GENERATE THUMBNAILS
         ----------------------------------------------------------------------------------*/

         // Calculate the total number of thumbnails to be generated used for progress reporting
         total = CountThumbnails(Settings.CurrentValue.Thumbnails.Video.Values, Duration ?? 0.0);

         Progress?.Report(0.0f);

         foreach (var item in Settings.CurrentValue.Thumbnails.Video)
         {
            double duration = Duration ?? 0.0f;

            // No point in generating thumbnails for a zero-length file
            if (duration == 0.0f) break;

            string label = item.Key;
            bool crop = item.Value.Crop;
            bool sprite = item.Value.Sprite;
            int height = item.Value.Height;
            int width = item.Value.Width;
            int count = Math.Min(item.Value.Count, (int)Math.Floor(duration));

            using var collection = new MagickImageCollection();

            for (int counter = 0; counter < Math.Max(1, count); counter++)
            {
               byte[]? thumbnail = null;
               int position = (int)((counter + 0.5) * duration / (count != 0 ? count : Math.Min(24, Math.Floor(duration))));
               string column = ((count >= 1) && !sprite) ? string.Format("{0}{1}", item.Key, counter) : label;

               if (!force)
               {
                  // Skip the thumbnail generation for this specific thumbnail if it already exists
                  if (!nullColumns.Contains(column, StringComparer.InvariantCultureIgnoreCase)) continue;
               }

               if (!sprite || (counter == 0)) Logger.LogTrace("Generating The {} Thumbnail For: {}", column, FullPath);

               // Generate the thumbnail
               if (!string.IsNullOrEmpty(FullPath)) thumbnail = GenerateThumbnail(FullPath, position, width, height, crop);

               // Report the progress
               Progress?.Report((float)++generated / (float)total);

               if ((thumbnail != null) && (thumbnail.Length > 0))
               {
                  // Add the newly generated thumbnail to the database
                  if (count >= 1)
                  {
                     if (sprite)
                     {
                        collection.Add(new MagickImage(thumbnail));
                     }
                     else
                     {
                        if (Thumbnails is not null) Thumbnails[counter] = thumbnail;
                     }
                  }
                  else
                  {
                     if (Thumbnails is not null) Thumbnails[label] = thumbnail;
                  }

                  thumbnails++;
               }
               else
               {
                  if (collection.Count > 0)
                  {
                     var last = collection.Last();
                     collection.Add(new MagickImage(new MagickColor(0, 0, 0, 0), last.Width, last.Height));
                  }
                  else
                  {
                     break;
                  }
               }
            }

            if (collection.Count > 0)
            {
               using var output = collection.AppendHorizontally();

               if (Thumbnails is not null) Thumbnails[label] = output.ToByteArray();
            }
         }

         Progress?.Report(1.0f);

         return thumbnails;
      }

      private readonly record struct TranscriptSegment(long Start, long End, string Text);

      private readonly record struct EmbeddedSubtitle(int Index, string? Language, string Codec);

      // Only the default model is bundled in the Docker image; any other model configured via
      // Transcription.Model (e.g. picking a larger checkpoint for better accuracy) is fetched here
      // the first time it's needed rather than bloating the image with every possible model. Guarded
      // by a static lock since multiple ParallelTasks transcription workers could otherwise race to
      // download the same missing model file at once.
      private static readonly SemaphoreSlim ModelDownloadLock = new(1, 1);

      private void EnsureModelDownloaded(string modelPath, ILogger logger)
      {
         if (File.Exists(modelPath)) return;

         ModelDownloadLock.Wait();

         try
         {
            // Re-check now that the lock is held, in case another thread already downloaded it.
            if (File.Exists(modelPath)) return;

            string filename = System.IO.Path.GetFileName(modelPath);
            string url = $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{filename}";
            string? directory = System.IO.Path.GetDirectoryName(modelPath);
            string temporaryPath = modelPath + ".download";

            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            logger.LogInformation("Downloading Whisper Model: {} -> {}", url, modelPath);

            var client = Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            client.Timeout = TimeSpan.FromMilliseconds(Settings.CurrentValue.Transcription.TimeoutMilliseconds);

            using (var response = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
            {
               response.EnsureSuccessStatusCode();

               using (var fileStream = File.Create(temporaryPath))
               {
                  response.Content.CopyToAsync(fileStream).GetAwaiter().GetResult();
               }
            }

            File.Move(temporaryPath, modelPath, overwrite: true);

            logger.LogInformation("Whisper Model Downloaded: {}", modelPath);
         }
         catch (Exception e)
         {
            logger.LogWarning("Failed To Download Whisper Model: {}, Because: {}", modelPath, e.Message);
         }
         finally
         {
            ModelDownloadLock.Release();
         }
      }

      private byte[]? ExtractAudio(string path)
      {
         string executable = System.IO.Path.Combine(Settings.CurrentValue.FFmpeg.Path ?? "", $"ffmpeg{Platform.Extension.Executable}");

         string[] arguments =
         [
            // Input file
            $"-i \"{path}\"",
            // Drop the video stream
            "-vn",
            // Downmix to mono
            "-ac 1",
            // Resample to 16kHz as expected by whisper.cpp
            "-ar 16000",
            // Encode as 16-bit PCM
            "-acodec pcm_s16le",
            // Overwrite output files
            "-y",
            // Output format: WAV
            "-f wav",
            // Output to stdout
            "-",
         ];

         return FFmpeg(executable, arguments, Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, Logger);
      }

      // Image-based subtitle formats (DVD/Blu-ray) are bitmaps, not text - they can't be converted
      // to WebVTT, so they're not worth exposing as a track.
      internal static readonly string[] UnsupportedSubtitleCodecs = ["dvd_subtitle", "hdmv_pgs_subtitle", "dvb_subtitle"];

      private List<EmbeddedSubtitle> GetEmbeddedSubtitles()
      {
         if (string.IsNullOrEmpty(FullPath)) return [];

         string executable = System.IO.Path.Combine(Settings.CurrentValue.FFmpeg.Path ?? "", $"ffprobe{Platform.Extension.Executable}");

         string[] arguments =
         [
            "-v quiet",
            "-print_format json",
            "-show_streams",
            "-select_streams s",
            $"\"{FullPath}\"",
         ];

         byte[]? output = FFmpeg(executable, arguments, Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, Logger);

         if (output is null || output.Length == 0) return [];

         try
         {
            var result = JsonDocument.Parse(output).RootElement;
            var subtitles = new List<EmbeddedSubtitle>();

            if (result.TryGetProperty("streams", out var streamsElement))
            {
               foreach (var stream in streamsElement.EnumerateArray())
               {
                  int index = stream.GetProperty("index").GetInt32();
                  string codec = stream.TryGetProperty("codec_name", out var codecElement) ? codecElement.GetString() ?? "" : "";

                  if (UnsupportedSubtitleCodecs.Contains(codec)) continue;

                  string? language = stream.TryGetProperty("tags", out var tagsElement) &&
                                      tagsElement.TryGetProperty("language", out var languageElement)
                                      ? languageElement.GetString() : null;

                  subtitles.Add(new EmbeddedSubtitle(index, language, codec));
               }
            }

            return subtitles;
         }
         catch (Exception e)
         {
            Logger.LogDebug("Failed To Probe Embedded Subtitles For: {}, Because: {}", FullPath, e.Message);

            return [];
         }
      }

      /// <summary>
      /// Extracts and converts one of the video file's embedded subtitle streams to WebVTT, or null
      /// if extraction fails. <paramref name="index"/> is the absolute ffprobe stream index (as
      /// stored in <see cref="Subtitles"/>), not a subtitle-relative one.
      /// </summary>
      public string? GenerateEmbeddedSubtitle(int index)
      {
         if (string.IsNullOrEmpty(FullPath)) return null;

         string executable = System.IO.Path.Combine(Settings.CurrentValue.FFmpeg.Path ?? "", $"ffmpeg{Platform.Extension.Executable}");

         string[] arguments =
         [
            $"-i \"{FullPath}\"",
            $"-map 0:{index}",
            "-c:s webvtt",
            "-f webvtt",
            "-y",
            "-",
         ];

         byte[]? output = FFmpeg(executable, arguments, Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, Logger);

         return (output is not null && output.Length > 0) ? Encoding.UTF8.GetString(output) : null;
      }

      private static string PlainTextFromVtt(string vtt)
      {
         var text = new List<string>();

         foreach (var line in vtt.Split('\n').Select(line => line.Trim()))
         {
            if (line.Length == 0) continue;
            if (line.StartsWith("WEBVTT", StringComparison.Ordinal)) continue;
            if (line.Contains("-->", StringComparison.Ordinal)) continue;
            if (line.All(char.IsDigit)) continue; // numeric cue identifier

            text.Add(line);
         }

         return string.Join(" ", text);
      }

      private void GenerateTranscriptFromEmbeddedSubtitles(List<EmbeddedSubtitle> subtitles)
      {
         Subtitles = JsonSerializer.Serialize(subtitles);
         TranscriptSegments = null;

         // Pick one stream to populate the searchable Transcript/TranscriptLanguage fields with:
         // the one matching the configured transcription language if there is one, else the first.
         string? language = Settings.CurrentValue.Transcription.Language;
         EmbeddedSubtitle primary = subtitles[0];

         if (!string.IsNullOrEmpty(language) && !string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase))
         {
            foreach (var subtitle in subtitles)
            {
               if (!string.Equals(subtitle.Language, language, StringComparison.OrdinalIgnoreCase)) continue;

               primary = subtitle;

               break;
            }
         }

         string? vtt = GenerateEmbeddedSubtitle(primary.Index);

         Transcript = string.IsNullOrEmpty(vtt) ? "" : PlainTextFromVtt(vtt);
         TranscriptLanguage = primary.Language;
      }

      /// <summary>
      /// Overrides the DetectSubtitles() method of the MediaFile, checking for and using the video
      /// file's own embedded subtitle streams in place of a whisper.cpp transcript, if any exist.
      /// </summary>
      public override bool DetectSubtitles(bool force = false)
      {
         // Subtitles is "[]" (not null) once a video has been checked and found to have no embedded
         // streams, distinguishing "checked, none found" from "never checked" - the latter is what
         // Scanner.ForceDetectMissingSubtitles backfills for already-indexed videos, without forcing
         // a redundant re-probe of videos whose answer (either way) is already known.
         if (!force && Subtitles is not null) return Subtitles != "[]";

         var embedded = GetEmbeddedSubtitles();

         if (embedded.Count == 0)
         {
            Subtitles = "[]";

            return false;
         }

         GenerateTranscriptFromEmbeddedSubtitles(embedded);

         return true;
      }

      /// <summary>
      /// Overrides the GenerateTranscript() method of the MediaFile generating a speech transcript
      /// for the video file's audio using whisper.cpp. Only called for videos without embedded
      /// subtitle streams - see DetectSubtitles() above.
      /// </summary>
      public override void GenerateTranscript(bool force = false)
      {
         if (!Settings.CurrentValue.Transcription.Enabled) return;
         if (!force && !string.IsNullOrEmpty(Transcript)) return;
         if (string.IsNullOrEmpty(FullPath)) return;

         DirectoryInfo temp = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName()));

         try
         {
            string audioPath = System.IO.Path.Combine(temp.FullName, "audio.wav");
            byte[]? audio = ExtractAudio(FullPath);

            if ((audio == null) || (audio.Length == 0))
            {
               Logger.LogDebug("No Audio Track Found For: {}", FullPath);

               Transcript = "";
               TranscriptLanguage = null;
               TranscriptSegments = null;

               return;
            }

            File.WriteAllBytes(audioPath, audio);

            EnsureModelDownloaded(Settings.CurrentValue.Transcription.Model, Logger);

            string executable = System.IO.Path.Combine(Settings.CurrentValue.Transcription.Path ?? "", $"whisper-cli{Platform.Extension.Executable}");
            string outputBase = System.IO.Path.Combine(temp.FullName, "output");

            string[] arguments =
            [
               // Path to the ggml model
               $"-m \"{Settings.CurrentValue.Transcription.Model}\"",
               // Language to transcribe in, or "auto" to detect
               $"-l {Settings.CurrentValue.Transcription.Language ?? "auto"}",
               // Write the transcript as JSON
               "-oj",
               // Output file path, without extension
               $"-of \"{outputBase}\"",
               // Input audio file
               $"\"{audioPath}\"",
            ];

            byte[]? output = FFmpeg(executable, arguments, Settings.CurrentValue.Transcription.TimeoutMilliseconds, true, Logger);

            if (output is not null && output.Length > 0)
            {
               Logger.LogTrace("{}", Encoding.UTF8.GetString(output));
            }

            string outputPath = outputBase + ".json";

            if (!File.Exists(outputPath))
            {
               Logger.LogWarning("Transcription Failed, No Output Produced For: {}", FullPath);

               Transcript = "";
               TranscriptLanguage = null;
               TranscriptSegments = null;

               return;
            }

            var result = JsonDocument.Parse(File.ReadAllText(outputPath)).RootElement;

            TranscriptLanguage = result.TryGetProperty("result", out var resultElement) &&
                                  resultElement.TryGetProperty("language", out var languageElement)
                                  ? languageElement.GetString() : null;

            var segments = new List<TranscriptSegment>();

            if (result.TryGetProperty("transcription", out var transcriptionElement))
            {
               foreach (var entry in transcriptionElement.EnumerateArray())
               {
                  string text = entry.GetProperty("text").GetString()?.Trim() ?? "";

                  if (text.Length == 0) continue;

                  // Whisper occasionally hallucinates a repetition loop (a character or short
                  // token repeated hundreds of times) on silence/music/noise. whisper.cpp's own
                  // entropy/logprob decoder-fail thresholds don't reliably catch this, so mirror
                  // OpenAI's reference implementation's compression-ratio check: a degenerate,
                  // highly-repetitive string compresses far better than natural language does.
                  if (IsRepetitive(text))
                  {
                     Logger.LogDebug("Repetitive Transcript Segment Discarded For: {}, Text: {}", FullPath, text);
                     continue;
                  }

                  long start = entry.GetProperty("offsets").GetProperty("from").GetInt64();
                  long end = entry.GetProperty("offsets").GetProperty("to").GetInt64();

                  segments.Add(new TranscriptSegment(start, end, text));
               }
            }

            segments = RemoveStuckSegments(segments);

            Transcript = string.Join(" ", segments.Select(segment => segment.Text));
            TranscriptSegments = segments.Count > 0 ? JsonSerializer.Serialize(segments) : null;
         }
         catch (Exception e)
         {
            Logger.LogWarning("Failed To Generate Transcript For: {}, Because: {}", FullPath, e.Message);

            Transcript = "";
            TranscriptLanguage = null;
            TranscriptSegments = null;
         }
         finally
         {
            temp.Delete(true);
         }
      }

      // Below this ratio the text is short/varied enough to be plausible speech. Above it, it's
      // almost certainly a hallucinated repetition loop. 2.4 matches the compression_ratio_threshold
      // OpenAI's reference Whisper implementation uses for the same purpose.
      private const double RepetitionCompressionRatioThreshold = 2.4;

      private static bool IsRepetitive(string text)
      {
         // Too short for the compression ratio to be meaningful; gzip's own overhead would dominate.
         if (text.Length < 50) return false;

         byte[] bytes = Encoding.UTF8.GetBytes(text);

         using MemoryStream compressed = new();

         using (GZipStream gzip = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
         {
            gzip.Write(bytes, 0, bytes.Length);
         }

         return (double)bytes.Length / compressed.Length > RepetitionCompressionRatioThreshold;
      }

      // Whisper.cpp conditions each chunk's decode on the previously transcribed text. On long
      // stretches of silence/music/noise this occasionally makes the decoder get "stuck" repeating
      // the same short phrase verbatim across many disjoint segments (e.g. a name transcribed once
      // correctly, then echoed for the next several minutes) - too short internally to trip
      // IsRepetitive, but implausible for genuine speech to produce identically, over and over,
      // across unrelated time windows. A segment is dropped once its exact text accounts for both
      // a meaningful share and a minimum count of all segments.
      private const double StuckSegmentRatioThreshold = 0.2;
      private const int StuckSegmentMinimumCount = 4;

      private List<TranscriptSegment> RemoveStuckSegments(List<TranscriptSegment> segments)
      {
         if (segments.Count < StuckSegmentMinimumCount) return segments;

         var counts = segments.CountBy(segment => segment.Text)
                               .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase);

         return segments.Where(segment =>
         {
            int count = counts[segment.Text];

            if ((count < StuckSegmentMinimumCount) || ((double)count / segments.Count < StuckSegmentRatioThreshold)) return true;

            Logger.LogDebug("Stuck Transcript Segment Discarded For: {}, Text: {}, Count: {}", FullPath, segment.Text, count);

            return false;
         }).ToList();
      }

      /// <summary>
      /// Builds a WebVTT subtitle track from the stored transcript segments, or null if there is
      /// no transcript (transcription disabled/pending/failed, or no audio track).
      /// </summary>
      public string? GenerateSubtitles()
      {
         if (string.IsNullOrEmpty(TranscriptSegments)) return null;

         var segments = JsonSerializer.Deserialize<List<TranscriptSegment>>(TranscriptSegments);

         if (segments is null || segments.Count == 0) return null;

         var content = new StringBuilder();

         content.AppendLine("WEBVTT");
         content.AppendLine();

         foreach (var segment in segments)
         {
            content.AppendLine($"{FormatTimestamp(segment.Start)} --> {FormatTimestamp(segment.End)}");
            content.AppendLine(segment.Text);
            content.AppendLine();
         }

         return content.ToString();
      }

      private static string FormatTimestamp(long milliseconds)
      {
         return TimeSpan.FromMilliseconds(milliseconds).ToString(@"hh\:mm\:ss\.fff");
      }

      public string GeneratePlaylist() => BuildMasterPlaylist(Resolution);

      /// <summary>
      /// The qualities of the master playlist from the highest down: the name of the playlist of
      /// each, the height of the 16:9 frame it fits in, its bandwidth in bit/s and its codecs.
      /// </summary>
      private static readonly (string name, int height, int bandwidth, string codecs)[] MasterQualities =
      [
         ("2160", 2160, 18000000, "avc1.640033,mp4a.40.2"),
         ("1080", 1080, 6000000, "avc1.640028,mp4a.40.2"),
         ("720", 720, 4000000, "avc1.64001f,mp4a.40.2"),
         ("480", 480, 2000000, "avc1.64001e,mp4a.40.2"),
         ("360", 360, 1000000, "avc1.640015,mp4a.40.2"),
         ("240", 240, 700000, "avc1.64000d,mp4a.40.2"),
      ];

      /// <summary>
      /// The 16:9 frame of the height of a quality, turned upright for a portrait video, or null if
      /// the size of the video isn't known.
      /// </summary>
      private static (long width, long height)? QualityFrame(ResolutionType source, int height)
      {
         if (source.Width is not long width || source.Height is not long tall || width <= 0 || tall <= 0) return null;

         // The long side of the frame, rounded up to an even number: 3840, 1920, 1280, 854, 640, 428
         long side = (long)Math.Ceiling(height * 16.0 / 9.0 / 2.0) * 2;

         return (width >= tall) ? (side, height) : (height, side);
      }

      /// <summary>
      /// The size of a video transcoded to a quality: fitted in a 16:9 frame of the height of the
      /// quality, turned upright for a portrait video, and never larger than the video itself.
      /// Both sides are even, as libx264 requires. Null if the size of the video isn't known.
      /// </summary>
      /// <param name="source">The resolution of the video.</param>
      /// <param name="height">The height of the quality, e.g. 1080.</param>
      internal static (long width, long height)? QualitySize(ResolutionType source, int height)
      {
         if (QualityFrame(source, height) is not var (boxWidth, boxHeight)) return null;

         long width = source.Width!.Value, tall = source.Height!.Value;
         double scale = Math.Min(1.0, Math.Min((double)boxWidth / width, (double)boxHeight / tall));

         static long Even(double value) => Math.Max(2, (long)Math.Round(value / 2.0) * 2);

         return (Even(width * scale), Even(tall * scale));
      }

      /// <summary>
      /// Builds the master playlist of a video, of the qualities up to the first one it fits in
      /// whole, so neither a wide nor a portrait video is left without a quality of its own size.
      /// A video of an unknown size only gets the playlist of its original quality.
      /// </summary>
      /// <param name="source">The resolution of the video.</param>
      internal static string BuildMasterPlaylist(ResolutionType source)
      {
         var content = new StringBuilder();

         content.AppendLine("#EXTM3U");
         content.AppendLine("#EXT-X-VERSION:7");

         List<string> variants = [];

         foreach (var quality in MasterQualities.Reverse())
         {
            if (QualitySize(source, quality.height) is not var (width, height) || QualityFrame(source, quality.height) is not var (frameWidth, frameHeight)) break;

            variants.Insert(0, string.Format(CultureInfo.InvariantCulture, "#EXT-X-STREAM-INF:BANDWIDTH={0},RESOLUTION={1}x{2},CODECS=\"{3}\"\n{4}.m3u8\n", quality.bandwidth, width, height, quality.codecs, quality.name));

            // The video fits in the frame of this quality whole, so the ones above would be the same
            if (source.Width <= frameWidth && source.Height <= frameHeight) break;
         }

         if (variants.Count == 0)
         {
            variants.Add("#EXT-X-STREAM-INF:BANDWIDTH=6000000,CODECS=\"avc1.640028,mp4a.40.2\"\noriginal.m3u8\n");
         }

         foreach (string variant in variants) content.AppendLine(variant);

         return content.ToString();
      }

      public string GeneratePlaylist(int segment, string quality = "")
      {
         var content = new StringBuilder();

         content.AppendLine("#EXTM3U");
         content.AppendLine("#EXT-X-VERSION:6");
         content.AppendLine(string.Format("#EXT-X-TARGETDURATION:{0}", segment));
         content.AppendLine("#EXT-X-MEDIA-SEQUENCE:0");
         content.AppendLine("#EXT-X-PLAYLIST-TYPE:VOD");
         content.AppendLine("#EXT-X-INDEPENDENT-SEGMENTS");

         List<double> durations = SegmentDurations(Duration, segment);

         for (int index = 0; index < durations.Count; index++)
         {
            content.AppendLine(string.Format(CultureInfo.InvariantCulture, "#EXTINF:{0:#.000000},", durations[index]));
            if (!string.IsNullOrEmpty(quality)) content.AppendLine(string.Format("{0}/{1:00000}.ts", quality, index));
            else content.AppendLine(string.Format("{0:00000}.ts", index));
         }

         content.AppendLine("#EXT-X-ENDLIST");

         return content.ToString();
      }

      /// <summary>
      /// The most segments transcoded at once, so a few players seeking around a library can't
      /// start more software encodes than the processor can run in real time.
      /// </summary>
      private static readonly SemaphoreSlim SegmentSlots = new(Math.Max(1, Environment.ProcessorCount / 2));

      /// <summary>
      /// The height and the video and buffer bitrates (in kbit/s) of the transcoding qualities.
      /// </summary>
      private static readonly Dictionary<string, (int height, int bitrate, int maxrate, int bufsize)> SegmentQualities = new(StringComparer.OrdinalIgnoreCase)
      {
         { "240p",   (240, 700, 700, 1400) },
         { "240",    (240, 700, 700, 1400) },
         { "360p",   (360, 1000, 1000, 2000) },
         { "360",    (360, 1000, 1000, 2000) },
         { "480p",   (480, 2000, 2000, 4000) },
         { "480",    (480, 2000, 2000, 4000) },
         { "720p",   (720, 4000, 4000, 8000) },
         { "720",    (720, 4000, 4000, 8000) },
         { "1080p",  (1080, 6000, 6000, 12000) },
         { "1080",   (1080, 6000, 6000, 12000) },
         { "4k",     (2160, 18000, 18000, 36000) },
         { "2160p",  (2160, 18000, 18000, 36000) },
         { "2160",   (2160, 18000, 18000, 36000) }
      };

      /// <summary>
      /// The shortest segment listed on its own. A shorter rest at the end of a video is added to
      /// the segment before it, since it may hold no frame at all, which the player fails on. Half a
      /// second keeps that segment within the target duration once rounded, as HLS requires.
      /// </summary>
      internal const double MinimumSegmentSeconds = 0.5;

      /// <summary>
      /// The durations of the segments of a video in its playlist: all of the segment duration but
      /// the last, which holds the rest of the video and at least <see cref="MinimumSegmentSeconds"/>
      /// unless the video is shorter than that.
      /// </summary>
      /// <param name="length">The duration of the video in seconds.</param>
      /// <param name="duration">The duration of each segment in seconds.</param>
      internal static List<double> SegmentDurations(double? length, int duration)
      {
         List<double> durations = [];

         if (length is null || length <= 0 || duration <= 0) return durations;

         for (int index = 0; (double)index * duration < length; index++)
         {
            durations.Add(Math.Min(duration, length.Value - (double)index * duration));
         }

         if (durations.Count > 1 && durations[^1] < MinimumSegmentSeconds)
         {
            durations[^2] += durations[^1];
            durations.RemoveAt(durations.Count - 1);
         }

         return durations;
      }

      /// <summary>
      /// The milliseconds a software encode is allowed for each second of a 1080p segment: a
      /// quarter of real time, which a slow processor still keeps up with at the veryfast preset.
      /// </summary>
      internal const int SegmentMillisecondsPerSecond = 4000;

      /// <summary>
      /// Builds the FFmpeg arguments that transcode one or more segments of a video to MPEG-TS on
      /// the standard output. The timestamps of the source are kept (-ss before -i with -copyts) so
      /// every segment lines up with the playlist and the segments before and after it.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="quality">The expected quality e.g. 240p, 360p, ..., 2160p or anything else to disable scaling.</param>
      /// <param name="sequence">The sequence number to start from.</param>
      /// <param name="duration">The duration of each segment in seconds.</param>
      /// <param name="count">The number of segments to transcode, or 0 for the rest of the video.</param>
      /// <param name="length">The duration of the video in seconds, needed when count is 0.</param>
      /// <param name="ffmpeg">The FFmpeg settings: hardware acceleration, encoders and decoders.</param>
      /// <param name="source">The resolution of the video, which a quality is fitted to if known.</param>
      internal static string[] BuildSegmentArguments(string path, string quality, int sequence, int duration, int count, double? length, FFmpegSettings ffmpeg, ResolutionType? source = null)
      {
         string? ecv = ffmpeg.Encoder?.Video;
         string? eca = ffmpeg.Encoder?.Audio;
         string? dcv = ffmpeg.Decoder?.Video;
         string? dca = ffmpeg.Decoder?.Audio;
         string? hwaccel = ffmpeg.HardwareAcceleration;
         double start = (double)sequence * duration;
         double? time = (count > 0) ? (double)count * duration : length - start;

         // The last segment also holds a rest too short to be a segment of its own, as listed
         double? rest = length - (start + time);
         if (count > 0 && rest > 0 && rest < MinimumSegmentSeconds) time = length - start;
         bool x264 = string.IsNullOrEmpty(ecv) || ecv.Equals("libx264", StringComparison.OrdinalIgnoreCase);

         List<string> arguments =
         [
            // Hardware acceleration method, if enabled
            !string.IsNullOrEmpty(hwaccel) ? $"-hwaccel {hwaccel}" : "",
            // Video decoder, if configured
            !string.IsNullOrEmpty(dcv) ? $"-c:v {dcv}" : "",
            // Audio decoder, if configured
            !string.IsNullOrEmpty(dca) ? $"-c:a {dca}" : "",
            // Start time, seeking the input to the closest keyframe before it
            string.Create(CultureInfo.InvariantCulture, $"-ss {start}"),
            // Duration of the segments, read from the input
            time is not null ? string.Create(CultureInfo.InvariantCulture, $"-t {time}") : "",
            // Keep the timestamps of the source, which the playlist and the player rely on
            "-copyts",
            // Input file
            $"-i \"{path}\"",
            // Only the first video stream that isn't a cover picture and the first audio stream, if
            // there is one: other audio tracks, data (e.g. timecode) and attachments (e.g. MKV fonts)
            // would only be transcoded for nothing or make the mpegts muxer fail.
            "-map 0:V:0",
            "-map 0:a:0?",
            // Video encoder, or libx264 by default
            !string.IsNullOrEmpty(ecv) ? $"-c:v {ecv}" : "-c:v libx264",
            // The default medium preset of libx264 encodes 1080p slower than real time
            x264 ? "-preset veryfast" : "",
            // 8-bit 4:2:0, as libx264 otherwise keeps the 10 bits or the 4:2:2 or 4:4:4 of a source
            // in profiles browsers other than Chrome don't decode, such as High 10
            x264 ? "-pix_fmt yuv420p" : "",
            // Audio encoder, or AAC by default
            !string.IsNullOrEmpty(eca) ? $"-c:a {eca}" : "-c:a aac",
         ];

         if (SegmentQualities.TryGetValue(quality ?? "", out var settings))
         {
            // The size the master playlist lists for the quality, or the height of the quality with
            // the width rounded to an even number, which libx264 requires, if the size isn't known
            string scale = (source is not null && QualitySize(source, settings.height) is var (width, height)) ? $"{width}:{height}" : $"-2:{settings.height}";

            arguments.Add($"-vf scale={scale} -b:v {settings.bitrate}k -maxrate {settings.maxrate}k -bufsize {settings.bufsize}k -b:a 128k");
         }

         // MPEG-TS on the standard output
         arguments.Add("-f mpegts");
         arguments.Add("pipe:1");

         return [.. arguments.Where(x => !string.IsNullOrEmpty(x))];
      }

      /// <summary>
      /// The milliseconds allowed to transcode the segments: the FFmpeg timeout, or more for long
      /// segments and videos larger than 1080p, so a slow software encode isn't killed halfway.
      /// </summary>
      /// <param name="timeout">The configured FFmpeg timeout in milliseconds.</param>
      /// <param name="seconds">The seconds of video to transcode.</param>
      /// <param name="resolution">The resolution of the video, if known.</param>
      internal static int SegmentTimeout(int timeout, double seconds, ResolutionType resolution)
      {
         double scale = Math.Max(1.0, ((double)(resolution.Width ?? 0) * (resolution.Height ?? 0)) / (1920.0 * 1080.0));
         double scaled = Math.Max(0.0, seconds) * SegmentMillisecondsPerSecond * scale;

         return (int)Math.Min(int.MaxValue, Math.Max(timeout, scaled));
      }

      /// <summary>
      /// Generates one or more segments of the video starting from the sequence number.
      /// </summary>
      /// <param name="quality">The expected quality e.g. 240p, 360p, ..., 2160p or anything else to disable scaling.</param>
      /// <param name="sequence">The sequence number to start from.</param>
      /// <param name="duration">The duration of each segment in seconds.</param>
      /// <param name="count">The number of segments to generate. If left 0, the rest of the video is generated as one.</param>
      /// <param name="cancellationToken">Cancels waiting for a free transcoding slot, e.g. when the player went away.</param>
      /// <returns>The generated segments in mpegts format, or null if they couldn't be generated.</returns>
      public byte[]? GenerateSegments(string quality, int sequence, int duration, int count = 0, CancellationToken cancellationToken = default)
      {
         string executable = System.IO.Path.Combine(Settings.CurrentValue.FFmpeg.Path ?? "", $"ffmpeg{Platform.Extension.Executable}");
         string[] arguments = BuildSegmentArguments(FullPath ?? "", quality, sequence, duration, count, Duration, Settings.CurrentValue.FFmpeg, Resolution);
         double seconds = (count > 0) ? (double)count * duration : (Duration ?? 0) - (double)sequence * duration;
         int timeout = SegmentTimeout(Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, seconds, Resolution);

         try
         {
            SegmentSlots.Wait(cancellationToken);
         }
         catch (OperationCanceledException)
         {
            Logger.LogDebug("Segment {} Of {} Not Generated, Because: The Request Was Cancelled", sequence, FullPath);
            return null;
         }

         try
         {
            byte[]? output = FFmpeg(executable, arguments, timeout, true, Logger);

            if (output is null || output.Length == 0)
            {
               Logger.LogWarning("Segment {} Of {} Could Not Be Generated", sequence, FullPath);
               return null;
            }

            return output;
         }
         catch (Exception e)
         {
            Logger.LogWarning("Segment {} Of {} Could Not Be Generated, Because: {}", sequence, FullPath, e.Message);
            return null;
         }
         finally
         {
            SegmentSlots.Release();
         }
      }

      #endregion // Video File Operations
   }
}
