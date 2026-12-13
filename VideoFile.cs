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
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Globalization;
using Microsoft.Extensions.Options;
using ImageMagick;
using Arcadeia.Configuration;
using Arcadeia.Services;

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
            Location = new LocationType();

            return;
         }

         string? output = null;
         string executable = Tools.Executable(Settings.CurrentValue.FFmpeg.Path, "ffprobe");

         string[] arguments =
         [
            "-v quiet",                      // Suppress output messages
            "-print_format json",            // Set output format to JSON
            "-show_format",                  // Show file format information
            "-show_streams",                 // Show stream information
            "-select_streams v:0",           // Select the first video stream
            $"{Tools.Quote(path)}"                    // Input file path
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

         /*--------------------------------------------------------------------------------
                                           LOCATION
         --------------------------------------------------------------------------------*/

         // Where the video was recorded, of the tags of the container it's probed for anyway
         Location = MediaMetadata.VideoLocation(fileInfo);
      }

      /// <summary>
      /// Reads what a process writes line by line until it writes no more, giving each line to
      /// whoever follows it as it comes. It's read to its end whatever comes of that, as a process
      /// nobody reads the writing of is stopped by it once the pipe between them is full.
      /// </summary>
      /// <param name="reader">What the process writes.</param>
      /// <param name="onLine">Given each line as it's read.</param>
      /// <returns>All that was read, a line each.</returns>
      internal static async Task<string> ReadLinesAsync(TextReader reader, Action<string> onLine)
      {
         var read = new StringBuilder();

         try
         {
            while (await reader.ReadLineAsync() is string line)
            {
               read.Append(line).Append('\n');

               try
               {
                  onLine(line);
               }
               catch
               {
                  // What it's followed for is no reason to stop reading it
               }
            }
         }
         catch
         {
            // The process may have been killed due to a timeout, closing the pipe mid-read.
         }

         return read.ToString();
      }

      /// <summary>
      /// Runs FFmpeg, or FFprobe, until it's done, its timeout is over or it's cancelled.
      /// </summary>
      /// <param name="executable">The executable to run.</param>
      /// <param name="arguments">Its arguments, the empty ones of which are left out.</param>
      /// <param name="timeout">The milliseconds it's given before it's stopped.</param>
      /// <param name="output">Whether what it writes to its standard output is returned.</param>
      /// <param name="logger">The logger, if any.</param>
      /// <param name="cancellationToken">Stops it once cancelled, e.g. when the one who asked for its output went away.</param>
      /// <param name="onError">Given each line it writes to its standard error as it's written, if any, for what it tells of how far it is.</param>
      /// <returns>Its output if asked for, or null if not, or if it failed, timed out or was cancelled.</returns>
      public static byte[]? FFmpeg(string executable, string[] arguments, int timeout, bool output = false, ILogger? logger = null, CancellationToken cancellationToken = default, Action<string>? onError = null)
      {
         if (cancellationToken.IsCancellationRequested) return null;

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

         // Stopped at once when cancelled, rather than left running for nobody until it's done
         using CancellationTokenRegistration cancellation = cancellationToken.Register(() =>
         {
            try
            {
               process.Kill(true);
            }
            catch
            {
               // It has exited already
            }
         });

         Task<string> errorTask = (onError is null) ? process.StandardError.ReadToEndAsync() : ReadLinesAsync(process.StandardError, onError);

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

         if (cancellationToken.IsCancellationRequested)
         {
            logger?.LogDebug("FFmpeg Execution Cancelled: {FileName} {Arguments}", process.StartInfo.FileName, process.StartInfo.Arguments);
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
         string executable = Tools.Executable(Settings.CurrentValue.FFmpeg.Path, "ffmpeg");

         string[] arguments =
         [
            // Seek to the specified position
            $"-ss {position}",
            // Input file
            $"-i {Tools.Quote(path)}",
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

      internal readonly record struct TranscriptSegment(long Start, long End, string Text);

      private readonly record struct EmbeddedSubtitle(int Index, string? Language, string Codec);

      // Only the default model is bundled in the Docker image; any other model configured via
      // Transcription.Model (e.g. picking a larger checkpoint for better accuracy) is fetched here
      // the first time it's needed rather than bloating the image with every possible model. Guarded
      // by a static lock since multiple ParallelTasks transcription workers could otherwise race to
      // download the same missing model file at once.
      private static readonly SemaphoreSlim ModelDownloadLock = new(1, 1);

      private static void EnsureModelDownloaded(string modelPath, int timeout, IServiceProvider? services, ILogger logger)
      {
         if (File.Exists(modelPath)) return;

         // nothing to download it with: whisper.cpp says so of the model it can't find
         if (services is null) return;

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

            var client = services.GetRequiredService<IHttpClientFactory>().CreateClient();
            client.Timeout = TimeSpan.FromMilliseconds(timeout);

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

      /// <summary>
      /// Why no audio came of a video, told of the kinds of its streams as ffprobe lists them, one
      /// to a line: it has none, or it has and FFmpeg failed to read it, as out of time or of a
      /// file it can't open. One whose streams couldn't be listed either counts as a failure.
      /// </summary>
      internal static TranscriptOutcome NoAudioOutcome(byte[]? streams)
      {
         if (streams is null) return TranscriptOutcome.Failed;

         bool audio = Encoding.UTF8.GetString(streams)
                              .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                              .Any(kind => kind.Trim(',').Equals("audio", StringComparison.OrdinalIgnoreCase));

         return audio ? TranscriptOutcome.Failed : TranscriptOutcome.NoAudio;
      }

      private static byte[]? ProbeStreamKinds(string path, FFmpegSettings ffmpeg, ILogger logger)
      {
         string executable = Tools.Executable(ffmpeg.Path, "ffprobe");

         string[] arguments =
         [
            "-v error",
            // The kind of each stream alone: video, audio, subtitle...
            "-show_entries stream=codec_type",
            "-of csv=p=0",
            $"{Tools.Quote(path)}",
         ];

         try
         {
            return FFmpeg(executable, arguments, ffmpeg.TimeoutMilliseconds, true, logger);
         }
         catch (Exception e)
         {
            logger.LogDebug("Failed To List The Streams Of: {}, Because: {}", path, e.Message);

            return null;
         }
      }

      /// <param name="timeout">How long it may take, in milliseconds: all of the audio is decoded, which of a film takes longer than what FFmpeg is otherwise given.</param>
      private static byte[]? ExtractAudio(string path, FFmpegSettings ffmpeg, int timeout, ILogger logger)
      {
         string executable = Tools.Executable(ffmpeg.Path, "ffmpeg");

         string[] arguments =
         [
            // Input file
            $"-i {Tools.Quote(path)}",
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

         return FFmpeg(executable, arguments, timeout, true, logger);
      }

      // Image-based subtitle formats (DVD/Blu-ray) are bitmaps, not text - they can't be converted
      // to WebVTT, so they're not worth exposing as a track. Nor is TTML, which FFmpeg writes and
      // has nothing to read with.
      internal static readonly string[] UnsupportedSubtitleCodecs = ["dvd_subtitle", "hdmv_pgs_subtitle", "dvb_subtitle", "ttml"];

      private List<EmbeddedSubtitle> GetEmbeddedSubtitles()
      {
         if (string.IsNullOrEmpty(FullPath)) return [];

         string executable = Tools.Executable(Settings.CurrentValue.FFmpeg.Path, "ffprobe");

         return [.. ProbeSubtitleTracks(FullPath, executable, Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, Logger).Select(track => new EmbeddedSubtitle(track.Index, track.Language, track.Codec))];
      }

      /// <summary>
      /// Probes a video for the subtitle streams in it the player can show, as it is now rather
      /// than as it was when it was scanned, with the titles that tell two of a language apart.
      /// </summary>
      public static List<Models.SubtitleTrack> ProbeSubtitleTracks(string path, string executable, int timeout, ILogger? logger = null)
      {
         string[] arguments =
         [
            "-v quiet",
            "-print_format json",
            "-show_streams",
            "-select_streams s",
            $"{Tools.Quote(path)}",
         ];

         byte[]? output = FFmpeg(executable, arguments, timeout, true, logger);

         if (output is null || output.Length == 0) return [];

         try
         {
            return ParseSubtitleTracks(output);
         }
         catch (Exception e)
         {
            logger?.LogDebug("Failed To Probe Embedded Subtitles For: {}, Because: {}", path, e.Message);

            return [];
         }
      }

      /// <summary>
      /// The subtitle streams the player can show of what ffprobe tells of the subtitle streams
      /// of a video, without those that are pictures rather than text.
      /// </summary>
      internal static List<Models.SubtitleTrack> ParseSubtitleTracks(byte[] json)
      {
         var subtitles = new List<Models.SubtitleTrack>();

         using JsonDocument document = JsonDocument.Parse(json);

         if (!document.RootElement.TryGetProperty("streams", out var streamsElement)) return subtitles;

         foreach (var stream in streamsElement.EnumerateArray())
         {
            int index = stream.GetProperty("index").GetInt32();
            string codec = stream.TryGetProperty("codec_name", out var codecElement) ? codecElement.GetString() ?? "" : "";

            if (UnsupportedSubtitleCodecs.Contains(codec)) continue;

            string? Tag(string name)
            {
               if (!stream.TryGetProperty("tags", out var tagsElement) || tagsElement.ValueKind != JsonValueKind.Object) return null;

               foreach (var tag in tagsElement.EnumerateObject())
               {
                  // Matroska writes its tags in lowercase, MP4 and others as they please
                  if (string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase) && tag.Value.ValueKind == JsonValueKind.String) return tag.Value.GetString();
               }

               return null;
            }

            bool Flag(string name)
            {
               return stream.TryGetProperty("disposition", out var dispositionElement) &&
                      dispositionElement.ValueKind == JsonValueKind.Object &&
                      dispositionElement.TryGetProperty(name, out var flagElement) &&
                      flagElement.ValueKind == JsonValueKind.Number &&
                      flagElement.GetInt32() != 0;
            }

            string? title = Tag("title")?.Trim();

            subtitles.Add(new Models.SubtitleTrack(index, Tag("language"), string.IsNullOrEmpty(title) ? null : title, codec, Flag("default"), Flag("forced")));
         }

         return subtitles;
      }

      /// <summary>
      /// Extracts and converts one of the video file's embedded subtitle streams to WebVTT, or null
      /// if extraction fails. <paramref name="index"/> is the absolute ffprobe stream index (as
      /// stored in <see cref="Subtitles"/>), not a subtitle-relative one.
      /// </summary>
      public string? GenerateEmbeddedSubtitle(int index)
      {
         if (string.IsNullOrEmpty(FullPath)) return null;

         string executable = Tools.Executable(Settings.CurrentValue.FFmpeg.Path, "ffmpeg");

         string[] arguments =
         [
            $"-i {Tools.Quote(FullPath)}",
            $"-map 0:{index}",
            "-c:s webvtt",
            "-f webvtt",
            "-y",
            "-",
         ];

         byte[]? output = FFmpeg(executable, arguments, Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, Logger);

         return (output is not null && output.Length > 0) ? Encoding.UTF8.GetString(output) : null;
      }

      /// <summary>
      /// The slowest a video is taken to be read at when its subtitles are extracted, which a
      /// disk of a network or one busy with a scan may come down to.
      /// </summary>
      private const long SubtitleBytesPerSecond = 20_000_000;

      /// <summary>
      /// How long extracting the subtitles of a video may take in milliseconds. All of the video
      /// is read for them, so a large one is given longer than the configured timeout, which
      /// applies when it's the longer of the two.
      /// </summary>
      /// <param name="bytes">The size of the video.</param>
      /// <param name="configured">The configured timeout in milliseconds.</param>
      internal static int SubtitleTimeout(long bytes, int configured)
      {
         long scaled = (bytes <= 0) ? 0 : (bytes / SubtitleBytesPerSecond + 1) * 1000;

         return (int)Math.Min(int.MaxValue, Math.Max(configured, scaled));
      }

      /// <summary>
      /// The subtitles extracted of the videos played lately, the least lately used of which are
      /// dropped once they're more than the bytes it's of.
      /// </summary>
      internal sealed class SubtitleCache(long capacity)
      {
         private readonly object _lock = new();
         private readonly Dictionary<string, LinkedListNode<(string Key, byte[] Subtitle)>> _nodes = [];
         private readonly LinkedList<(string Key, byte[] Subtitle)> _used = new();

         private long _bytes;

         public long Bytes
         {
            get
            {
               lock (_lock) return _bytes;
            }
         }

         public int Count
         {
            get
            {
               lock (_lock) return _nodes.Count;
            }
         }

         public bool TryGet(string key, out byte[] subtitle)
         {
            lock (_lock)
            {
               if (_nodes.TryGetValue(key, out var node))
               {
                  _used.Remove(node);
                  _used.AddFirst(node);
                  subtitle = node.Value.Subtitle;

                  return true;
               }
            }

            subtitle = [];

            return false;
         }

         public void Set(string key, byte[] subtitle)
         {
            lock (_lock)
            {
               if (_nodes.Remove(key, out var existing))
               {
                  _used.Remove(existing);
                  _bytes -= existing.Value.Subtitle.Length;
               }

               // One that would leave room for no other isn't worth dropping all the others for
               if (subtitle.Length > capacity) return;

               _nodes[key] = _used.AddFirst((key, subtitle));
               _bytes += subtitle.Length;

               while (_bytes > capacity && _used.Last is { } last)
               {
                  _used.RemoveLast();
                  _nodes.Remove(last.Value.Key);
                  _bytes -= last.Value.Subtitle.Length;
               }
            }
         }
      }

      /// <summary>
      /// The subtitles of the videos played lately, of 64 MB at most, which is those of a dozen
      /// films with dozens of languages each.
      /// </summary>
      private static readonly SubtitleCache ExtractedSubtitles = new(64 * 1024 * 1024);

      /// <summary>
      /// The videos whose subtitles are being extracted now, so that two players of a video, or
      /// two picks in one, don't each have all of it read at once.
      /// </summary>
      private static readonly Dictionary<string, (SemaphoreSlim Gate, int Waiting)> SubtitleGates = [];

      /// <summary>
      /// The arguments ffmpeg extracts subtitle streams of a video to WebVTT with in one read of
      /// it: one of them to its output, and the others each to a file of its index in a folder.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="index">The index of the stream written to the output.</param>
      /// <param name="others">The indexes of the streams written to files, if any.</param>
      /// <param name="folder">The folder the files are written to.</param>
      internal static string[] BuildSubtitleArguments(string path, int index, IEnumerable<int> others, string folder)
      {
         List<string> arguments = ["-y", $"-i {Tools.Quote(path)}"];

         foreach (int other in others.Where(other => other != index).Distinct())
         {
            string file = System.IO.Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{other}.vtt"));

            arguments.Add(string.Create(CultureInfo.InvariantCulture, $"-map 0:{other} -c:s webvtt -f webvtt {Tools.Quote(file)}"));
         }

         arguments.Add(string.Create(CultureInfo.InvariantCulture, $"-map 0:{index} -c:s webvtt -f webvtt -"));

         return [.. arguments];
      }

      /// <summary>
      /// Extracts a subtitle stream of a video to WebVTT and, in the same read of the video, the
      /// other ones too, as picking another is the likeliest thing to follow. One of them that
      /// can't be converted fails them all, so the one asked for is then extracted alone, unless
      /// the time ran out, which it would again.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="index">The index of the stream asked for.</param>
      /// <param name="indexes">The indexes of all the subtitle streams of the video.</param>
      /// <param name="timeout">How long a read of the video may take in milliseconds.</param>
      /// <param name="run">Runs ffmpeg with the arguments, returning its output, or nothing if it failed.</param>
      /// <returns>The subtitles extracted by their index, without the one asked for if it failed.</returns>
      internal static Dictionary<int, byte[]> ExtractSubtitles(string path, int index, IReadOnlyCollection<int> indexes, int timeout, Func<string[], byte[]?> run)
      {
         return ExtractSubtitles(path, index, indexes, timeout, run, out _);
      }

      /// <param name="apart">Whether the subtitles of the video are to be read apart from now on: the read of them all failed with time left, and that of the one alone didn't, so it's one of the others that can't be converted.</param>
      /// <inheritdoc cref="ExtractSubtitles(string, int, IReadOnlyCollection{int}, int, Func{string[], byte[]?})"/>
      internal static Dictionary<int, byte[]> ExtractSubtitles(string path, int index, IReadOnlyCollection<int> indexes, int timeout, Func<string[], byte[]?> run, out bool apart)
      {
         apart = false;

         Dictionary<int, byte[]> subtitles = [];
         int[] others = [.. indexes.Where(other => other != index).Distinct()];
         bool refused = false;

         if (others.Length > 0)
         {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "arcadeia-subtitles-" + Guid.NewGuid().ToString("N"));
            Stopwatch stopwatch = Stopwatch.StartNew();

            try
            {
               Directory.CreateDirectory(folder);

               byte[]? output = run(BuildSubtitleArguments(path, index, others, folder));

               // FFmpeg itself gave them up, rather than the folder they're written to
               refused = output is not { Length: > 0 };

               // What's left of a read that failed or was stopped looks whole and isn't
               if (output is { Length: > 0 })
               {
                  subtitles[index] = output;

                  foreach (int other in others)
                  {
                     string file = System.IO.Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{other}.vtt"));

                     if (!File.Exists(file)) continue;

                     byte[] subtitle = File.ReadAllBytes(file);

                     if (subtitle.Length > 0) subtitles[other] = subtitle;
                  }

                  return subtitles;
               }
            }
            catch (IOException)
            {
               // No room or no leave to write to the temporary folder: extract the one alone
               subtitles.Clear();
            }
            catch (UnauthorizedAccessException)
            {
               subtitles.Clear();
            }
            finally
            {
               try
               {
                  if (Directory.Exists(folder)) Directory.Delete(folder, true);
               }
               catch
               {
                  // Left for the system to clean up
               }
            }

            if (stopwatch.ElapsedMilliseconds >= timeout) return subtitles;
         }

         byte[]? alone = run(BuildSubtitleArguments(path, index, [], ""));

         if (alone is { Length: > 0 })
         {
            subtitles[index] = alone;
            apart = refused;
         }

         return subtitles;
      }

      /// <summary>
      /// A subtitle stream of a video in WebVTT for the player, or nothing when it has no such
      /// stream or it can't be extracted. The first one asked for has all of the video read, for
      /// as long as a video of its size takes, and the others extracted along with it; they're
      /// then kept, so that another language shows at once. The read goes on when the request is
      /// given up, for the next request to find it done rather than start it again. A request
      /// waiting for the read of another holds no thread meanwhile: a player that asks for all
      /// the subtitles of a video at once would else leave none for the read itself.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="index">The index of the stream among all the streams of the video.</param>
      /// <param name="ffmpeg">The ffmpeg executable.</param>
      /// <param name="ffprobe">The ffprobe executable.</param>
      /// <param name="configured">The configured timeout in milliseconds.</param>
      /// <param name="cancellationToken">Cancels waiting for another read of the video to end.</param>
      public static Task<byte[]?> ReadEmbeddedSubtitleAsync(string path, int index, string ffmpeg, string ffprobe, int configured, ILogger? logger = null, CancellationToken cancellationToken = default)
      {
         return ReadEmbeddedSubtitleAsync(
            path, index, configured, ExtractedSubtitles,
            () => ProbeSubtitleTracks(path, ffprobe, configured, logger),
            (arguments, timeout) => FFmpeg(ffmpeg, arguments, timeout, true, logger),
            cancellationToken);
      }

      /// <summary>
      /// As above, of the subtitles kept in the cache, with the video probed and ffmpeg run by
      /// what's given, which is ffprobe and ffmpeg unless it's a test.
      /// </summary>
      /// <param name="probe">Probes the video for its subtitle streams.</param>
      /// <param name="run">Runs ffmpeg with the arguments and the timeout in milliseconds, returning its output, or nothing if it failed.</param>
      internal static async Task<byte[]?> ReadEmbeddedSubtitleAsync(string path, int index, int configured, SubtitleCache cache, Func<List<Models.SubtitleTrack>> probe, Func<string[], int, byte[]?> run, CancellationToken cancellationToken = default)
      {
         FileInfo file = new(path);

         if (!file.Exists) return null;

         string video = string.Create(CultureInfo.InvariantCulture, $"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}");

         string Key(int stream) => string.Create(CultureInfo.InvariantCulture, $"{video}|{stream}");

         if (cache.TryGet(Key(index), out byte[] kept)) return kept;

         SemaphoreSlim gate;

         lock (SubtitleGates)
         {
            SubtitleGates.TryGetValue(video, out var entry);
            gate = entry.Gate ?? new SemaphoreSlim(1, 1);
            SubtitleGates[video] = (gate, entry.Waiting + 1);
         }

         bool entered = false;

         try
         {
            await gate.WaitAsync(cancellationToken);
            entered = true;

            // Extracted by the read waited for
            if (cache.TryGet(Key(index), out kept)) return kept;

            List<Models.SubtitleTrack> tracks = probe();

            // Not one of its subtitles, as far as can be told
            if (tracks.Count > 0 && !tracks.Any(track => track.Index == index)) return null;

            int timeout = SubtitleTimeout(file.Length, configured);

            // A video one of whose subtitles can't be converted fails the read of them all each
            // time, so once that's known each of them is read alone, in one read rather than two
            string apartKey = video + "|apart";
            int[] together = cache.TryGet(apartKey, out _) ? [] : [.. tracks.Select(track => track.Index)];

            // Not stopped when the request is: see above
            var subtitles = ExtractSubtitles(path, index, together, timeout, arguments => run(arguments, timeout), out bool apart);

            foreach (var subtitle in subtitles)
            {
               cache.Set(Key(subtitle.Key), subtitle.Value);
            }

            if (apart) cache.Set(apartKey, []);

            return subtitles.GetValueOrDefault(index);
         }
         catch (OperationCanceledException)
         {
            return null;
         }
         finally
         {
            if (entered) gate.Release();

            lock (SubtitleGates)
            {
               var entry = SubtitleGates[video];

               if (entry.Waiting <= 1) SubtitleGates.Remove(video);
               else SubtitleGates[video] = (entry.Gate, entry.Waiting - 1);
            }
         }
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

         Transcribe(out string transcript, out string? language, out string? segments);

         Transcript = transcript;
         TranscriptLanguage = language;
         TranscriptSegments = segments;
      }

      /// <summary>
      /// Transcribes the speech of the video with whisper.cpp whether transcription is enabled or
      /// not, as when it's asked for of this video alone. Nothing of the video is changed by it:
      /// what comes of it is stored with <see cref="StoreTranscript"/>.
      /// </summary>
      /// <param name="transcript">The plain text of the transcript, empty when there's none.</param>
      /// <param name="language">The language whisper.cpp transcribed it in, if it said.</param>
      /// <param name="segments">The timestamped segments as JSON, or null when there are none.</param>
      /// <returns>What came of it.</returns>
      public TranscriptOutcome Transcribe(out string transcript, out string? language, out string? segments)
      {
         if (string.IsNullOrEmpty(FullPath))
         {
            (transcript, language, segments) = ("", null, null);

            return TranscriptOutcome.Failed;
         }

         return Transcribe(FullPath, Settings.CurrentValue, Services, Logger, out transcript, out language, out segments, ProgressOf(Services, string.IsNullOrEmpty(Id) ? null : MediaLibrary.Key(Id)));
      }

      /// <summary>
      /// What tells the transcription queue how far the transcribing of a video is, for the
      /// details of the video to show, whichever worker of the queue it is that transcribes it.
      /// </summary>
      /// <param name="services">The services the queue is one of.</param>
      /// <param name="id">The Id of the video, which is what the queue knows it by.</param>
      /// <returns>Null when there's no queue to tell or no Id to tell it of, and nothing is told then.</returns>
      internal static Action<int>? ProgressOf(IServiceProvider? services, string? id)
      {
         if ((services is null) || string.IsNullOrEmpty(id)) return null;

         ITranscriptionQueue? queue = services.GetService<ITranscriptionQueue>();

         return (queue is null) ? null : percent => queue.Report(id, percent);
      }

      /// <summary>
      /// How far whisper.cpp says it is in a line it writes when asked to print its progress, as
      /// "whisper_print_progress_callback: progress =  35%", or null of any other line.
      /// </summary>
      /// <returns>The percentage, from 0 to 100.</returns>
      internal static int? ParseTranscriptionProgress(string? line)
      {
         if (string.IsNullOrEmpty(line)) return null;

         var match = System.Text.RegularExpressions.Regex.Match(line, @"\bprogress\s*=\s*(\d{1,3})\s*%");

         if (!match.Success) return null;

         return Math.Clamp(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100);
      }

      /// <summary>
      /// Whether what came of transcribing a video replaces the transcript stored of it. A
      /// transcript does; finding no speech or no audio does only when there's no transcript to
      /// lose by it, and a failure never does.
      /// </summary>
      /// <param name="outcome">What came of transcribing the video.</param>
      /// <param name="stored">The segments of the transcript stored of the video, if any.</param>
      internal static bool ReplacesTranscript(TranscriptOutcome outcome, string? stored)
      {
         return outcome switch
         {
            TranscriptOutcome.Transcribed => true,
            TranscriptOutcome.NoSpeech or TranscriptOutcome.NoAudio => string.IsNullOrEmpty(stored),
            _ => false,
         };
      }

      /// <summary>
      /// Stores what came of <see cref="Transcribe(out string, out string?, out string?)"/>, unless
      /// it's to be left as it is, see <see cref="ReplacesTranscript"/>.
      /// </summary>
      public void StoreTranscript(TranscriptOutcome outcome, string transcript, string? language, string? segments)
      {
         if (!ReplacesTranscript(outcome, TranscriptSegments)) return;

         Transcript = transcript;
         TranscriptLanguage = language;
         TranscriptSegments = segments;
      }

      /// <summary>
      /// Transcribes the speech of a video file with whisper.cpp: its audio is extracted with
      /// FFmpeg as 16 kHz mono, and what whisper.cpp writes of it is read back.
      /// </summary>
      /// <param name="path">The full path of the video file.</param>
      /// <param name="settings">The settings, of which those of FFmpeg and of transcription are used.</param>
      /// <param name="services">The services to download a missing model with, or null to not download one.</param>
      /// <param name="logger">The logger to use.</param>
      /// <param name="transcript">The plain text of the transcript, empty when there's none.</param>
      /// <param name="language">The language whisper.cpp transcribed it in, if it said.</param>
      /// <param name="segments">The timestamped segments as JSON, or null when there are none.</param>
      /// <param name="progress">Told how far whisper.cpp is, in percent, from when it's started and as it says so itself: nothing is told of reading the audio or of downloading the model before it.</param>
      /// <returns>What came of it.</returns>
      internal static TranscriptOutcome Transcribe(string path, Configuration.Settings settings, IServiceProvider? services, ILogger logger, out string transcript, out string? language, out string? segments, Action<int>? progress = null)
      {
         (transcript, language, segments) = ("", null, null);

         DirectoryInfo temp = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName()));

         try
         {
            string audioPath = System.IO.Path.Combine(temp.FullName, "audio.wav");
            // the audio of a film takes longer to decode than what FFmpeg is otherwise given, and
            // is part of transcribing it, so it's given as long as that is
            int timeout = Math.Max(settings.FFmpeg.TimeoutMilliseconds, settings.Transcription.TimeoutMilliseconds);
            byte[]? audio = ExtractAudio(path, settings.FFmpeg, timeout, logger);

            if ((audio == null) || (audio.Length == 0))
            {
               // none to read, or FFmpeg failed to read what there is
               TranscriptOutcome outcome = NoAudioOutcome(ProbeStreamKinds(path, settings.FFmpeg, logger));

               if (outcome == TranscriptOutcome.NoAudio)
               {
                  logger.LogDebug("No Audio Track Found For: {}", path);
               }
               else
               {
                  logger.LogWarning("Failed To Read The Audio Of: {}", path);
               }

               return outcome;
            }

            File.WriteAllBytes(audioPath, audio);

            EnsureModelDownloaded(settings.Transcription.Model, settings.Transcription.TimeoutMilliseconds, services, logger);

            string executable = Tools.Executable(settings.Transcription.Path, "whisper-cli");
            string outputBase = System.IO.Path.Combine(temp.FullName, "output");

            string[] arguments =
            [
               // Path to the ggml model
               $"-m {Tools.Quote(settings.Transcription.Model)}",
               // Language to transcribe in, or "auto" to detect
               $"-l {settings.Transcription.Language ?? "auto"}",
               // Write the transcript as JSON
               "-oj",
               // Print how far it is as it goes, every 5% of the audio or so
               (progress is null) ? "" : "-pp",
               // Output file path, without extension
               $"-of {Tools.Quote(outputBase)}",
               // Input audio file
               $"{Tools.Quote(audioPath)}",
            ];

            // it's at the start from here on, the audio read and the model there
            progress?.Invoke(0);

            Action<string>? follow = (progress is null) ? null : line =>
            {
               if (ParseTranscriptionProgress(line) is int percent) progress(percent);
            };

            byte[]? output = FFmpeg(executable, arguments, settings.Transcription.TimeoutMilliseconds, true, logger, onError: follow);

            if (output is not null && output.Length > 0)
            {
               logger.LogTrace("{}", Encoding.UTF8.GetString(output));
            }

            string outputPath = outputBase + ".json";

            if (!File.Exists(outputPath))
            {
               logger.LogWarning("Transcription Failed, No Output Produced For: {}", path);

               return TranscriptOutcome.Failed;
            }

            var result = JsonDocument.Parse(File.ReadAllText(outputPath)).RootElement;

            string? spoken = result.TryGetProperty("result", out var resultElement) &&
                             resultElement.TryGetProperty("language", out var languageElement)
                             ? languageElement.GetString() : null;

            var found = new List<TranscriptSegment>();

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
                     logger.LogDebug("Repetitive Transcript Segment Discarded For: {}, Text: {}", path, text);
                     continue;
                  }

                  long start = entry.GetProperty("offsets").GetProperty("from").GetInt64();
                  long end = entry.GetProperty("offsets").GetProperty("to").GetInt64();

                  found.Add(new TranscriptSegment(start, end, text));
               }
            }

            found = RemoveStuckSegments(found, path, logger);

            transcript = string.Join(" ", found.Select(segment => segment.Text));
            language = spoken;
            segments = found.Count > 0 ? JsonSerializer.Serialize(found) : null;

            return (found.Count > 0) ? TranscriptOutcome.Transcribed : TranscriptOutcome.NoSpeech;
         }
         catch (Exception e)
         {
            logger.LogWarning("Failed To Generate Transcript For: {}, Because: {}", path, e.Message);

            (transcript, language, segments) = ("", null, null);

            return TranscriptOutcome.Failed;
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

      internal static List<TranscriptSegment> RemoveStuckSegments(List<TranscriptSegment> segments, string path, ILogger logger)
      {
         if (segments.Count < StuckSegmentMinimumCount) return segments;

         // counted whatever its case, as it's looked up: counted by its case and looked up
         // without, [music] and [Music] in one transcript were the same key twice, which threw
         // and lost all of the transcript
         var counts = segments.CountBy(segment => segment.Text, StringComparer.OrdinalIgnoreCase)
                               .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase);

         return segments.Where(segment =>
         {
            int count = counts[segment.Text];

            if ((count < StuckSegmentMinimumCount) || ((double)count / segments.Count < StuckSegmentRatioThreshold)) return true;

            logger.LogDebug("Stuck Transcript Segment Discarded For: {}, Text: {}, Count: {}", path, segment.Text, count);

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

      /// <summary>
      /// Builds the master playlist of the video: its copy, if its streams can be copied, and the
      /// qualities it's transcoded to below it.
      /// </summary>
      /// <param name="start">The time the player starts at in seconds, if not at the start.</param>
      public string GeneratePlaylist(double? start = null)
      {
         // The video is opened with this playlist, so it's when a probe of it that failed is tried again
         SegmentPlan plan = GetSegmentPlan(Settings.CurrentValue.Streaming.Segments.Duration, true);

         return BuildMasterPlaylist(Upright(Resolution, plan.Info?.Rotation ?? 0), plan.Copy ? (plan.Info!.BitRate!.Value, OriginalCodecs(plan.Info)) : null, StartOffset(start, Duration));
      }

      /// <summary>
      /// The time a player is to start at, as the playlists tell it: within the video, rounded to
      /// the millisecond, or null for its start or a time that isn't one.
      /// </summary>
      /// <param name="start">The time asked for in seconds.</param>
      /// <param name="length">The duration of the video in seconds, if known.</param>
      internal static double? StartOffset(double? start, double? length)
      {
         if (start is not double time || !double.IsFinite(time) || time <= 0) return null;
         if (length is double end && time >= end) return null;

         return Math.Round(time, 3);
      }

      /// <summary>
      /// The query that passes the time the player starts at on to a playlist of the master one.
      /// </summary>
      private static string StartQuery(double? start) => (start is double time) ? string.Create(CultureInfo.InvariantCulture, $"?start={time}") : "";

      /// <summary>
      /// What a probe of a video tells of its streams: whether they can be copied as they are into
      /// the segments, which the player plays, instead of being transcoded.
      /// </summary>
      internal sealed record StreamInfo(string? Format, string? VideoCodec, string? PixelFormat, string? Profile, int? Level, string? AudioCodec, string? AudioProfile, double? BitRate, string? AudioLayout = null, int Rotation = 0, int? AudioChannels = null);

      /// <summary>
      /// How the segments of a video are made: of its streams copied between its keyframes, the
      /// starts of which are listed, or transcoded at even steps when they're not.
      /// </summary>
      internal sealed record SegmentPlan(StreamInfo? Info, List<double>? Starts)
      {
         public static readonly SegmentPlan None = new(null, null);

         /// <summary>
         /// Whether the probe of the video failed, as when it ran out of time on a busy disk,
         /// rather than told that the video can't be copied. It's then tried again.
         /// </summary>
         public bool Failed { get; init; }

         /// <summary>Whether the video is copied into the segments of its original quality.</summary>
         public bool Copy => Starts is not null && Info is not null;

         /// <summary>Whether the audio is copied too, along with the video.</summary>
         public bool CopyAudio => Copy && CanCopyAudio(Info!);
      }

      /// <summary>
      /// The audio filter that keeps transcoded audio in a channel layout AAC has a configuration
      /// of: the 5.1 of a source of 5.1 with side channels, as of AC-3 or DTS, which would be
      /// AAC of a program config element otherwise that browsers fail to decode.
      /// </summary>
      internal const string AudioLayout = "aformat=channel_layouts=5.1|stereo|mono";

      /// <summary>
      /// The bitrate in kbit/s of transcoded AAC of a number of channels: 384 for 5.1, 192 for
      /// stereo and 96 for mono, or 192 if it isn't known. A quality below 720p, for a slow
      /// connection, takes 128 at most.
      /// </summary>
      /// <param name="channels">The number of channels of the source, if known.</param>
      /// <param name="height">The height of the quality, if the video is scaled to one.</param>
      internal static int AudioBitRate(int? channels, int? height = null)
      {
         int rate = channels switch
         {
            >= 6 => 384,
            1 => 96,
            _ => 192,
         };

         return (height < 720) ? Math.Min(rate, 128) : rate;
      }

      /// <summary>
      /// The highest bitrate in bit/s of a video copied as it is. Beyond it a copy would fill the
      /// buffer of the player in fewer seconds than it keeps, so Chrome drops video ahead of where
      /// it's playing and it stalls, and it's transcoded to a quality of a bitrate of its own.
      /// </summary>
      internal const double MaximumCopyBitRate = 20000000;

      /// <summary>
      /// The seconds a segment starts before its keyframe, so the keyframe is never left out of it
      /// for its time being rounded in the probe, while no frame before it is let in.
      /// </summary>
      internal const double KeyframeMargin = 0.001;

      /// <summary>
      /// The most segment durations a copied segment may last, as of keyframes far apart. A video
      /// of keyframes further apart, or of an index that has too few of them, is transcoded at even
      /// steps rather than in segments that long, each of which is held in memory whole.
      /// </summary>
      internal const int MaximumCopySegments = 3;

      /// <summary>
      /// The most segments a playlist may list. A duration read from a file's own header, or (before
      /// the server-owned fields are restored) sent in a PATCH, sizes the playlist; without a bound an
      /// inflated duration would build a list and a string in proportion to it. At the default segment
      /// length this is far longer than any real video, so it never truncates genuine content.
      /// </summary>
      internal const int MaximumSegments = 100_000;

      /// <summary>
      /// Reads the format and the first video and audio streams of an ffprobe probe in JSON.
      /// </summary>
      /// <param name="json">The output of ffprobe.</param>
      /// <param name="length">The duration of the video in seconds, for its bitrate if not given.</param>
      /// <param name="size">The size of the video in bytes, for its bitrate if not given.</param>
      /// <returns>The streams of the video, or null if the probe can't be read.</returns>
      internal static StreamInfo? ParseStreamInfo(string json, double? length, long? size)
      {
         try
         {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            static int? Number(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;
            static bool Picture(JsonElement stream) => stream.TryGetProperty("disposition", out var disposition) && Number(disposition, "attached_pic") == 1;
            static int Rotation(JsonElement stream) => stream.TryGetProperty("side_data_list", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(data => data.TryGetProperty("rotation", out var rotation) && rotation.ValueKind == JsonValueKind.Number ? (int)rotation.GetDouble() : 0).FirstOrDefault(rotation => rotation != 0) : 0;

            JsonElement? video = null, audio = null;

            if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
            {
               foreach (JsonElement stream in streams.EnumerateArray())
               {
                  string? type = Text(stream, "codec_type");

                  if (video is null && type == "video" && !Picture(stream)) video = stream;
                  else if (audio is null && type == "audio") audio = stream;
               }
            }

            string? format = null;
            double? bitRate = null;

            if (root.TryGetProperty("format", out var container))
            {
               format = Text(container, "format_name");

               if (double.TryParse(Text(container, "bit_rate"), NumberStyles.Float, CultureInfo.InvariantCulture, out double rate) && rate > 0) bitRate = rate;
            }

            if (bitRate is null && length > 0 && size > 0) bitRate = size.Value * 8.0 / length.Value;

            return new StreamInfo(format,
                                  video is { } v ? Text(v, "codec_name") : null,
                                  video is { } p ? Text(p, "pix_fmt") : null,
                                  video is { } f ? Text(f, "profile") : null,
                                  video is { } l ? Number(l, "level") : null,
                                  audio is { } a ? Text(a, "codec_name") : null,
                                  audio is { } r ? Text(r, "profile") : null,
                                  bitRate,
                                  audio is { } c ? Text(c, "channel_layout") : null,
                                  video is { } o ? Rotation(o) : 0,
                                  audio is { } h ? Number(h, "channels") : null);
         }
         catch (JsonException)
         {
            return null;
         }
      }

      /// <summary>
      /// Whether the video of a file can be copied into the segments: 8-bit 4:2:0 H.264, which
      /// every browser plays, of a bitrate the player buffers, in Matroska or MP4, whose index
      /// FFmpeg seeks to a keyframe with exactly, and not rotated, as of a phone, which MPEG-TS
      /// can't tell of while transcoding turns the picture upright.
      /// </summary>
      internal static bool CanCopyVideo(StreamInfo info)
      {
         string format = info.Format ?? "";
         bool indexed = format.Contains("matroska") || format.Split(',').Contains("mp4");

         return indexed && info.VideoCodec == "h264" && info.PixelFormat is "yuv420p" or "yuvj420p" && info.BitRate is > 0 and <= MaximumCopyBitRate && info.Rotation % 360 == 0;
      }

      /// <summary>
      /// Whether the audio of a file can be copied along with its video: AAC-LC in mono, stereo
      /// or 5.1, which the player plays in every browser, unlike AAC of another layout, which has
      /// no channel configuration of its own. Any other audio is transcoded to AAC.
      /// </summary>
      internal static bool CanCopyAudio(StreamInfo info) => info.AudioCodec == "aac" && info.AudioProfile == "LC" && info.AudioLayout is "mono" or "stereo" or "5.1";

      /// <summary>
      /// The codecs of a video copied as it is, as the master playlist lists them: avc1 of the
      /// profile and level of its H.264 and the AAC-LC it's copied or transcoded to.
      /// </summary>
      internal static string OriginalCodecs(StreamInfo info)
      {
         (int profile, int constraints) = info.Profile switch
         {
            "Constrained Baseline" => (0x42, 0xE0),
            "Baseline" => (0x42, 0x00),
            "Main" => (0x4D, 0x40),
            "Extended" => (0x58, 0x00),
            _ => (0x64, 0x00),
         };

         int level = info.Level is > 0 and < 256 ? info.Level.Value : 0x28;

         return string.Format(CultureInfo.InvariantCulture, "avc1.{0:x2}{1:x2}{2:x2},mp4a.40.2", profile, constraints, level);
      }

      /// <summary>
      /// Builds the ffprobe arguments that find the keyframe each segment would start at: the one
      /// at or before every step of the segment duration, read from the index of the video, the
      /// same as FFmpeg seeks to.
      /// </summary>
      internal static string[] BuildKeyframeArguments(string path, double length, int duration)
      {
         List<string> steps = [];

         for (int index = 1; index <= MaximumSegments && (double)index * duration < length; index++)
         {
            steps.Add(string.Create(CultureInfo.InvariantCulture, $"{index * duration}%+#1"));
         }

         return
         [
            "-v error",
            // The first video stream that isn't a cover picture, the one copied
            "-select_streams V:0",
            "-show_entries packet=pts_time,flags",
            steps.Count > 0 ? $"-read_intervals {string.Join(",", steps)}" : "-read_intervals %+#1",
            "-of csv=p=0",
            $"{Tools.Quote(path)}"
         ];
      }

      /// <summary>
      /// Reads the times of the keyframes of the probe of <see cref="BuildKeyframeArguments"/>,
      /// one a line, or null if any packet it found isn't a keyframe or has no time, as in a file
      /// without an index, which FFmpeg can't seek to a keyframe of exactly.
      /// </summary>
      internal static List<double>? ParseKeyframes(string csv)
      {
         List<double> keyframes = [];

         foreach (string line in csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
         {
            string[] fields = line.Split(',');

            if (fields.Length < 2 || !fields[1].StartsWith('K') || !double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) return null;

            keyframes.Add(time);
         }

         return keyframes;
      }

      /// <summary>
      /// The starts of the segments of a video copied between its keyframes: the start of the
      /// video, then each keyframe, a little before it, that's later than the one before it and
      /// leaves at least <see cref="MinimumSegmentSeconds"/> before and after it.
      /// </summary>
      /// <param name="keyframes">The keyframes the steps of the segment duration were found at.</param>
      /// <param name="length">The duration of the video in seconds.</param>
      internal static List<double> KeyframeStarts(IEnumerable<double> keyframes, double length)
      {
         List<double> starts = [0];

         foreach (double keyframe in keyframes)
         {
            double start = Math.Round(keyframe - KeyframeMargin, 6);

            if (start < starts[^1] + MinimumSegmentSeconds || start > length - MinimumSegmentSeconds) continue;

            starts.Add(start);
         }

         return starts;
      }

      /// <summary>
      /// The durations of the segments of the starts of <see cref="KeyframeStarts"/>.
      /// </summary>
      internal static List<double> StartDurations(List<double> starts, double length)
      {
         List<double> durations = [];

         for (int index = 0; index < starts.Count; index++)
         {
            durations.Add(((index + 1 < starts.Count) ? starts[index + 1] : length) - starts[index]);
         }

         return durations;
      }

      /// <summary>
      /// The plans of the segments of the videos played lately, and when each was probed, as the
      /// playlist and each segment of a video are requested of a video of their own. A video is
      /// probed again once it's changed, and the plans are all forgotten once there are too many.
      /// </summary>
      private static readonly ConcurrentDictionary<string, (SegmentPlan Plan, long Probed)> SegmentPlans = new();

      /// <summary>
      /// The most plans of segments kept at once.
      /// </summary>
      private const int MaximumSegmentPlans = 256;

      /// <summary>
      /// How long a probe that failed is left before it's tried again, in milliseconds, so that a
      /// video whose probe runs out of time isn't waited for each time it's opened.
      /// </summary>
      internal const long SegmentPlanRetryMilliseconds = 60_000;

      /// <summary>
      /// The plan of the segments of a video of the ones kept, or of a probe of it when there's
      /// none. A plan whose probe failed is kept too, as the playlists and the segments of a
      /// video being played must all be of the one plan: the segments of every quality are cut
      /// where it says. It's probed again when the video is next opened, if not just now.
      /// </summary>
      /// <param name="plans">The plans kept, and when each was probed.</param>
      /// <param name="key">What the video is kept by: its path, size and time of change.</param>
      /// <param name="opening">Whether the video is being opened, of its master playlist, rather than played on.</param>
      /// <param name="now">The time now in milliseconds.</param>
      /// <param name="probe">Probes the video.</param>
      internal static SegmentPlan ResolveSegmentPlan(ConcurrentDictionary<string, (SegmentPlan Plan, long Probed)> plans, string key, bool opening, long now, Func<SegmentPlan> probe)
      {
         if (plans.TryGetValue(key, out var kept))
         {
            bool retry = kept.Plan.Failed && opening && (now - kept.Probed >= SegmentPlanRetryMilliseconds);

            if (!retry) return kept.Plan;
         }

         SegmentPlan plan = probe();

         if (plans.Count >= MaximumSegmentPlans) plans.Clear();

         plans[key] = (plan, now);

         return plan;
      }

      /// <summary>
      /// How the segments of the video are made: copied between its keyframes, if its streams can
      /// be and they're found, or transcoded at even steps.
      /// </summary>
      /// <param name="duration">The duration of each segment in seconds.</param>
      /// <param name="opening">Whether the video is being opened, of its master playlist.</param>
      private SegmentPlan GetSegmentPlan(int duration, bool opening = false)
      {
         if (string.IsNullOrEmpty(FullPath) || Duration is not double length || length <= 0 || duration <= 0) return SegmentPlan.None;

         FileInfo file = new(FullPath);

         if (!file.Exists) return SegmentPlan.None;

         string key = string.Create(CultureInfo.InvariantCulture, $"{FullPath}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{duration}");

         return ResolveSegmentPlan(SegmentPlans, key, opening, Environment.TickCount64, () => ProbeSegmentPlan(FullPath, length, file.Length, duration));
      }

      /// <summary>
      /// Probes a video for whether its streams can be copied and, if so, for the keyframes its
      /// segments start at.
      /// </summary>
      private SegmentPlan ProbeSegmentPlan(string path, double length, long size, int duration)
      {
         string executable = Tools.Executable(Settings.CurrentValue.FFmpeg.Path, "ffprobe");
         int timeout = Settings.CurrentValue.FFmpeg.TimeoutMilliseconds;

         try
         {
            string[] arguments =
            [
               "-v error",
               "-show_entries stream=codec_type,codec_name,profile,level,pix_fmt,channel_layout,channels:stream_side_data=rotation:stream_disposition=attached_pic:format=format_name,bit_rate",
               "-of json",
               $"{Tools.Quote(path)}"
            ];

            byte[]? output = FFmpeg(executable, arguments, timeout, true, Logger);
            StreamInfo? info = (output is null) ? null : ParseStreamInfo(Encoding.UTF8.GetString(output), length, size);

            if (info is null)
            {
               Logger.LogDebug("Streams Of {} Not Probed, So It's Transcoded Until They Are", path);
               return new SegmentPlan(null, null) { Failed = true };
            }

            if (!CanCopyVideo(info)) return new SegmentPlan(info, null);

            output = FFmpeg(executable, BuildKeyframeArguments(path, length, duration), timeout, true, Logger);

            // The probe itself failed, as out of time, which tells nothing of the keyframes
            if (output is null)
            {
               Logger.LogDebug("Keyframes Of {} Not Probed, So It's Transcoded Until They Are", path);
               return new SegmentPlan(info, null) { Failed = true };
            }

            List<double>? keyframes = ParseKeyframes(Encoding.UTF8.GetString(output));

            if (keyframes is null)
            {
               Logger.LogDebug("Keyframes Of {} Not Found, So It's Transcoded", path);
               return new SegmentPlan(info, null);
            }

            List<double> starts = KeyframeStarts(keyframes, length);

            if (StartDurations(starts, length).Max() > MaximumCopySegments * duration)
            {
               Logger.LogDebug("Keyframes Of {} Too Far Apart, So It's Transcoded", path);
               return new SegmentPlan(info, null);
            }

            return new SegmentPlan(info, starts);
         }
         catch (Exception e)
         {
            Logger.LogDebug("Streams Of {} Not Probed, Because: {}", path, e.Message);
            return new SegmentPlan(null, null) { Failed = true };
         }
      }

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
      /// The size of a video as it's shown: with its sides swapped when it's turned a quarter, as
      /// a phone held upright records it. The size a video is stored with is the one it's coded
      /// in, while FFmpeg turns the picture upright before it's scaled.
      /// </summary>
      /// <param name="source">The resolution the video is coded in.</param>
      /// <param name="rotation">The degrees the video is turned by when it's shown.</param>
      internal static ResolutionType Upright(ResolutionType source, int rotation)
      {
         return (Math.Abs(rotation) % 180 == 90) ? new ResolutionType(source.Height, source.Width) : source;
      }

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
      /// <param name="original">The bitrate in bit/s and the codecs of the video copied as it is, if it can be, which takes the place of the qualities of its size or bitrate and above.</param>
      /// <param name="start">The time the player starts at, passed on to each playlist, if any.</param>
      internal static string BuildMasterPlaylist(ResolutionType source, (double bitRate, string codecs)? original = null, double? start = null)
      {
         string query = StartQuery(start);
         var content = new StringBuilder();

         content.AppendLine("#EXTM3U");
         content.AppendLine("#EXT-X-VERSION:7");

         List<string> variants = [];

         foreach (var quality in MasterQualities.Reverse())
         {
            if (QualitySize(source, quality.height) is not var (width, height) || QualityFrame(source, quality.height) is not var (frameWidth, frameHeight)) break;

            bool whole = source.Width <= frameWidth && source.Height <= frameHeight;

            // The copy of the video takes the place of the quality of its own size
            if (whole && original is not null) break;

            // Nor is a quality of a higher bitrate than the copy listed, which the player would
            // take for a better one than the copy and transcode for nothing
            if (original is var (copyRate, _) && quality.bandwidth >= copyRate) continue;

            variants.Insert(0, string.Format(CultureInfo.InvariantCulture, "#EXT-X-STREAM-INF:BANDWIDTH={0},RESOLUTION={1}x{2},CODECS=\"{3}\"\n{4}.m3u8{5}\n", quality.bandwidth, width, height, quality.codecs, quality.name, query));

            // The video fits in the frame of this quality whole, so the ones above would be the same
            if (whole) break;
         }

         if (original is var (bitRate, codecs))
         {
            string resolution = (source.Width > 0 && source.Height > 0) ? string.Create(CultureInfo.InvariantCulture, $",RESOLUTION={source.Width}x{source.Height}") : "";

            variants.Insert(0, string.Format(CultureInfo.InvariantCulture, "#EXT-X-STREAM-INF:BANDWIDTH={0}{1},CODECS=\"{2}\"\noriginal.m3u8{3}\n", (long)Math.Ceiling(bitRate), resolution, codecs, query));
         }

         if (variants.Count == 0)
         {
            variants.Add($"#EXT-X-STREAM-INF:BANDWIDTH=6000000,CODECS=\"avc1.640028,mp4a.40.2\"\noriginal.m3u8{query}\n");
         }

         foreach (string variant in variants) content.AppendLine(variant);

         return content.ToString();
      }

      public string GeneratePlaylist(int segment, string quality = "", double? start = null)
      {
         SegmentPlan plan = GetSegmentPlan(segment);
         List<double> durations = (plan.Starts is not null && Duration is double length) ? StartDurations(plan.Starts, length) : SegmentDurations(Duration, segment);

         return BuildMediaPlaylist(durations, segment, quality, StartOffset(start, Duration));
      }

      /// <summary>
      /// Builds the playlist of the segments of a quality of a video, of their durations, with a
      /// target duration that each of them, rounded, is within, as HLS requires.
      /// </summary>
      /// <param name="durations">The durations of the segments in seconds.</param>
      /// <param name="segment">The duration of each segment in seconds, the least target duration.</param>
      /// <param name="quality">The quality of the segments, or empty for the original one.</param>
      /// <param name="start">The time the player starts at, if not at the start, which it loads the segments from rather than from the first one.</param>
      internal static string BuildMediaPlaylist(List<double> durations, int segment, string quality = "", double? start = null)
      {
         var content = new StringBuilder();
         int target = durations.Select(duration => (int)Math.Round(duration, MidpointRounding.AwayFromZero)).Append(segment).Max();

         content.AppendLine("#EXTM3U");
         content.AppendLine("#EXT-X-VERSION:6");
         content.AppendLine(string.Format(CultureInfo.InvariantCulture, "#EXT-X-TARGETDURATION:{0}", target));
         content.AppendLine("#EXT-X-MEDIA-SEQUENCE:0");
         content.AppendLine("#EXT-X-PLAYLIST-TYPE:VOD");
         if (start is double time) content.AppendLine(string.Create(CultureInfo.InvariantCulture, $"#EXT-X-START:TIME-OFFSET={time},PRECISE=YES"));
         content.AppendLine("#EXT-X-INDEPENDENT-SEGMENTS");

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
      private static readonly int SegmentSlotCount = Math.Max(1, Environment.ProcessorCount / 2);

      private static readonly SemaphoreSlim SegmentSlots = new(SegmentSlotCount, SegmentSlotCount);

      /// <summary>
      /// A per-user ceiling on transcoding, on top of <see cref="SegmentSlots"/>. Without it one user
      /// can take every global slot, and with enough parallel requests pile up waiters that each hold
      /// a request thread. The running cap is below the global count (so one user never takes them all)
      /// and the waiter bound is well above what any player queues ahead (so an ordinary stream, which
      /// fetches a few segments in sequence, never meets it). Keyed by library core; skipped when
      /// authentication is off, where there is a single tenant.
      /// </summary>
      private static readonly int PerUserSegmentSlotCount = Math.Max(1, SegmentSlotCount / 2);

      private const int PerUserSegmentWaiters = 16;

      private static readonly Dictionary<string, (SemaphoreSlim Gate, int Waiting)> SegmentGates = [];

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

         for (int index = 0; index < MaximumSegments && (double)index * duration < length; index++)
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
      /// <param name="channels">The number of audio channels of the video, for the bitrate of its audio, if known.</param>
      internal static string[] BuildSegmentArguments(string path, string quality, int sequence, int duration, int count, double? length, FFmpegSettings ffmpeg, ResolutionType? source = null, int? channels = null)
      {
         double start = (double)sequence * duration;
         double? time = (count > 0) ? (double)count * duration : length - start;

         // The last segment also holds a rest too short to be a segment of its own, as listed
         double? rest = length - (start + time);
         if (count > 0 && rest > 0 && rest < MinimumSegmentSeconds) time = length - start;

         return BuildSegmentArguments(path, quality, start, time, ffmpeg, source, channels: channels);
      }

      /// <summary>
      /// Builds the FFmpeg arguments that make the segments of a video between two times on the
      /// standard output in MPEG-TS: of its video copied as it is, if asked and the quality is the
      /// original one, or transcoded.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="quality">The expected quality e.g. 240p, 360p, ..., 2160p or anything else to disable scaling.</param>
      /// <param name="start">The time the segments start at in seconds.</param>
      /// <param name="time">The duration of the segments in seconds, or null for the rest of the video.</param>
      /// <param name="ffmpeg">The FFmpeg settings: hardware acceleration, encoders and decoders.</param>
      /// <param name="source">The resolution of the video, which a quality is fitted to if known.</param>
      /// <param name="copyVideo">Whether to copy the video, which must start at a keyframe at the start.</param>
      /// <param name="copyAudio">Whether to copy the audio along with the video too.</param>
      /// <param name="channels">The number of audio channels of the video, for the bitrate of its audio, if known.</param>
      internal static string[] BuildSegmentArguments(string path, string quality, double start, double? time, FFmpegSettings ffmpeg, ResolutionType? source = null, bool copyVideo = false, bool copyAudio = false, int? channels = null)
      {
         if (copyVideo && !SegmentQualities.ContainsKey(quality ?? "")) return BuildCopyArguments(path, start, time, ffmpeg, copyAudio, channels);

         string? ecv = ffmpeg.Encoder?.Video;
         string? eca = ffmpeg.Encoder?.Audio;
         string? dcv = ffmpeg.Decoder?.Video;
         string? dca = ffmpeg.Decoder?.Audio;
         string? hwaccel = ffmpeg.HardwareAcceleration;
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
            $"-i {Tools.Quote(path)}",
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
            // In a channel layout every browser decodes
            $"-af {AudioLayout}",
            // At a bitrate of its channels, or less for a quality below 720p
            $"-b:a {AudioBitRate(channels, SegmentQualities.TryGetValue(quality ?? "", out var scaled) ? scaled.height : null)}k",
         ];

         if (SegmentQualities.TryGetValue(quality ?? "", out var settings))
         {
            // The size the master playlist lists for the quality, or the height of the quality with
            // the width rounded to an even number, which libx264 requires, if the size isn't known
            string scale = (source is not null && QualitySize(source, settings.height) is var (width, height)) ? $"{width}:{height}" : $"-2:{settings.height}";

            arguments.Add($"-vf scale={scale} -b:v {settings.bitrate}k -maxrate {settings.maxrate}k -bufsize {settings.bufsize}k");
         }

         // MPEG-TS on the standard output
         arguments.Add("-f mpegts");
         arguments.Add("pipe:1");

         return [.. arguments.Where(x => !string.IsNullOrEmpty(x))];
      }

      /// <summary>
      /// Builds the FFmpeg arguments that copy the video of the segments between two times as it
      /// is, with its audio copied too or transcoded to AAC. The start must be a little before a
      /// keyframe and the end a little before the next one, as <see cref="KeyframeStarts"/> are.
      /// FFmpeg may seek to a keyframe before the start, as it does in Matroska, so the packets
      /// before the start are dropped, and those of the next segment, from the end on, too, so
      /// the segments follow each other exactly, none of them twice.
      /// </summary>
      internal static string[] BuildCopyArguments(string path, double start, double? time, FFmpegSettings ffmpeg, bool copyAudio, int? channels = null)
      {
         string? eca = ffmpeg.Encoder?.Audio;
         string? dca = ffmpeg.Decoder?.Audio;
         // Rounded as the starts are, rather than a little off of their sum
         double? end = (time is not null) ? Math.Round(start + time.Value, 6) : null;

         // The packets of a stream outside of the segments, of the expression of the noise filter
         List<string> outside = [];
         if (start > 0) outside.Add(string.Create(CultureInfo.InvariantCulture, $"lt(pts*tb\\,{start})"));
         if (end is not null) outside.Add(string.Create(CultureInfo.InvariantCulture, $"gte(pts*tb\\,{end})"));
         string drop = string.Join("+", outside);

         // The decoded audio between the start and the end, of its own timestamps
         List<string> trim = [];
         if (start > 0) trim.Add(string.Create(CultureInfo.InvariantCulture, $"start={start}"));
         if (end is not null) trim.Add(string.Create(CultureInfo.InvariantCulture, $"end={end}"));

         List<string> arguments =
         [
            // Audio decoder, if configured and the audio is transcoded
            !copyAudio && !string.IsNullOrEmpty(dca) ? $"-c:a {dca}" : "",
            // Read the packets from the keyframe FFmpeg seeks to, rather than decode and drop the
            // frames before the start, which a copy can't, while the audio is read the same
            start > 0 ? "-noaccurate_seek" : "",
            start > 0 ? string.Create(CultureInfo.InvariantCulture, $"-ss {start}") : "",
            // Keep the timestamps of the source, which the playlist and the player rely on
            "-copyts",
            // Input file
            $"-i {Tools.Quote(path)}",
            // The same streams as transcoded
            "-map 0:V:0",
            "-map 0:a:0?",
            // The video as it is, of the segments alone, with the start codes MPEG-TS needs, which
            // FFmpeg doesn't always add of itself, as when the first packet holds no picture, and
            // the parameter sets on every keyframe, not only on IDR frames, so a segment that
            // starts on another keyframe, as of an open GOP, is played on its own after a seek
            "-c:v copy",
            drop.Length > 0 ? $"-bsf:v h264_mp4toannexb,dump_extra=freq=keyframe,noise=drop={drop}" : "-bsf:v h264_mp4toannexb,dump_extra=freq=keyframe",
            // The audio as it is too, of the segments alone, or transcoded to AAC of them alone
            copyAudio ? "-c:a copy" : (!string.IsNullOrEmpty(eca) ? $"-c:a {eca}" : "-c:a aac"),
            copyAudio && drop.Length > 0 ? $"-bsf:a noise=drop={drop}" : "",
            !copyAudio ? (trim.Count > 0 ? $"-af atrim={string.Join(":", trim)},{AudioLayout}" : $"-af {AudioLayout}") : "",
            !copyAudio ? $"-b:a {AudioBitRate(channels)}k" : "",
            // Stop reading a second after the end, past the frames decoded before its keyframe
            end is not null ? string.Create(CultureInfo.InvariantCulture, $"-to {Math.Round(end.Value + 1, 6)}") : "",
            // Keep the first segment at the start of the video too, rather than shift it later for
            // the frames decoded before the first one is shown
            "-avoid_negative_ts disabled",
            // MPEG-TS on the standard output
            "-f mpegts",
            "pipe:1",
         ];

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
      /// Generates one or more segments of the video starting from the sequence number: of its
      /// video copied as it is between its keyframes in its original quality if it can be, which
      /// takes no transcoding slot, or else transcoded.
      /// </summary>
      /// <param name="quality">The expected quality e.g. 240p, 360p, ..., 2160p or anything else to disable scaling.</param>
      /// <param name="sequence">The sequence number to start from.</param>
      /// <param name="duration">The duration of each segment in seconds.</param>
      /// <param name="count">The number of segments to generate. If left 0, the rest of the video is generated as one.</param>
      /// <param name="cancellationToken">Cancels waiting for a free transcoding slot and stops FFmpeg, e.g. when the player went away.</param>
      /// <param name="outcome">Whether the segments were generated and, if not, why.</param>
      /// <returns>The generated segments in mpegts format, or null if they couldn't be generated.</returns>
      public byte[]? GenerateSegments(string quality, int sequence, int duration, int count, out SegmentOutcome outcome, CancellationToken cancellationToken = default)
      {
         byte[]? segments = GenerateSegments(quality, sequence, duration, count, out bool exists, cancellationToken);

         outcome = (segments is not null) ? SegmentOutcome.Generated
                 : !exists ? SegmentOutcome.NoSuchSegment
                 : cancellationToken.IsCancellationRequested ? SegmentOutcome.Cancelled
                 : SegmentOutcome.Failed;

         return segments;
      }

      /// <summary>
      /// What came of generating segments of a video: they were, the video has none of that
      /// number, the request was given up meanwhile, or FFmpeg failed.
      /// </summary>
      public enum SegmentOutcome { Generated, NoSuchSegment, Cancelled, Failed }

      private byte[]? GenerateSegments(string quality, int sequence, int duration, int count, out bool exists, CancellationToken cancellationToken)
      {
         exists = true;

         string path = FullPath ?? "";
         FFmpegSettings ffmpeg = Settings.CurrentValue.FFmpeg;
         SegmentPlan plan = GetSegmentPlan(duration);
         quality ??= "";

         if (plan.Starts is { } starts && (sequence < 0 || sequence >= starts.Count))
         {
            Logger.LogDebug("Segment {} Of {} Not Generated, Because: It Has {} Segments", sequence, FullPath, starts.Count);
            exists = false;
            return null;
         }

         // The original quality of a video copied between its keyframes, which takes no slot
         bool copied = plan.Copy && !SegmentQualities.ContainsKey(quality);

         if (copied)
         {
            double start = plan.Starts![sequence];
            int next = (count > 0) ? sequence + count : plan.Starts.Count;
            double? time = (next < plan.Starts.Count) ? Math.Round(plan.Starts[next] - start, 6) : null;
            int timeout = SegmentTimeout(ffmpeg.TimeoutMilliseconds, time ?? (Duration ?? 0) - start, new ResolutionType());
            byte[]? copy = null;

            try
            {
               copy = FFmpeg(Executable, BuildSegmentArguments(path, quality, start, time, ffmpeg, Resolution, true, plan.CopyAudio, plan.Info?.AudioChannels), timeout, true, Logger, cancellationToken);
            }
            catch (Exception e)
            {
               Logger.LogWarning("Segment {} Of {} Could Not Be Copied, Because: {}", sequence, FullPath, e.Message);
            }

            if (copy is { Length: > 0 }) return copy;

            if (cancellationToken.IsCancellationRequested)
            {
               Logger.LogDebug("Segment {} Of {} Not Generated, Because: The Request Was Cancelled", sequence, FullPath);
               return null;
            }

            Logger.LogWarning("Segment {} Of {} Could Not Be Copied, So It's Transcoded", sequence, FullPath);
         }

         if (TranscodeArguments(path, plan, Duration, Resolution, ffmpeg, quality, sequence, duration, count) is not var (arguments, seconds))
         {
            Logger.LogDebug("Segment {} Of {} Not Generated, Because: The Video Has No Such Segment", sequence, FullPath);
            exists = false;
            return null;
         }

         return TranscodeSegments(arguments, sequence, seconds, cancellationToken);
      }

      /// <summary>
      /// The FFmpeg executable of the settings.
      /// </summary>
      private string Executable => Tools.Executable(Settings.CurrentValue.FFmpeg.Path, "ffmpeg");

      /// <summary>
      /// The FFmpeg arguments that transcode segments of a video, and the seconds of it they hold,
      /// as its plan cuts it: between its keyframes or at even steps. Null if it has no such
      /// segment, as past its end.
      /// </summary>
      /// <param name="path">The full path of the video.</param>
      /// <param name="plan">How the segments of the video are made.</param>
      /// <param name="length">The duration of the video in seconds, if known.</param>
      /// <param name="resolution">The resolution of the video.</param>
      /// <param name="ffmpeg">The FFmpeg settings.</param>
      /// <param name="quality">The quality, or empty for the original one.</param>
      /// <param name="sequence">The sequence number of the first segment.</param>
      /// <param name="duration">The duration of each segment in seconds.</param>
      /// <param name="count">The number of segments, or 0 for the rest of the video.</param>
      internal static (string[] arguments, double seconds)? TranscodeArguments(string path, SegmentPlan plan, double? length, ResolutionType resolution, FFmpegSettings ffmpeg, string quality, int sequence, int duration, int count)
      {
         if (sequence < 0) return null;

         // The size the picture has once FFmpeg has turned it upright, which it's scaled from
         resolution = Upright(resolution, plan.Info?.Rotation ?? 0);

         if (plan.Starts is { } starts)
         {
            if (sequence >= starts.Count) return null;

            double start = starts[sequence];
            int next = (count > 0) ? sequence + count : starts.Count;
            double? time = (next < starts.Count) ? Math.Round(starts[next] - start, 6) : null;

            return (BuildSegmentArguments(path, quality, start, time, ffmpeg, resolution, channels: plan.Info?.AudioChannels), time ?? (length ?? 0) - start);
         }

         if (length is not null && sequence >= SegmentDurations(length, duration).Count) return null;

         double seconds = (count > 0) ? (double)count * duration : (length ?? 0) - (double)sequence * duration;

         return (BuildSegmentArguments(path, quality, sequence, duration, count, length, ffmpeg, resolution, plan.Info?.AudioChannels), seconds);
      }

      /// <summary>
      /// Transcodes segments of the video once there's a transcoding slot free.
      /// </summary>
      /// <param name="arguments">The arguments of FFmpeg that transcode the segments.</param>
      /// <param name="sequence">The sequence number of the first segment, for the log.</param>
      /// <param name="seconds">The seconds of video to transcode, for the timeout.</param>
      /// <param name="cancellationToken">Cancels waiting for a free transcoding slot and stops the transcode, e.g. when the player went away.</param>
      private byte[]? TranscodeSegments(string[] arguments, int sequence, double seconds, CancellationToken cancellationToken)
      {
         int timeout = SegmentTimeout(Settings.CurrentValue.FFmpeg.TimeoutMilliseconds, seconds, Resolution);

         // Take the per-user slot before the global one, so a user waiting for their own ceiling isn't
         // already holding a shared slot. With authentication off there's one tenant, so it's skipped.
         bool perUser = Settings.CurrentValue.Security.Authentication.Enabled;
         string core = MediaLibrary.Core;
         SemaphoreSlim? gate = null;

         if (perUser)
         {
            lock (SegmentGates)
            {
               SegmentGates.TryGetValue(core, out var entry);

               // Past the waiter bound the segment is refused rather than queued, the way a timed-out
               // transcode is: the player already copes with that, and only a flood ever reaches here.
               if (entry.Waiting >= PerUserSegmentWaiters)
               {
                  Logger.LogWarning("Segment {} Of {} Not Generated, Because: Too Many Of This User's Segments Are In Flight", sequence, FullPath);

                  return null;
               }

               gate = entry.Gate ?? new SemaphoreSlim(PerUserSegmentSlotCount, PerUserSegmentSlotCount);

               SegmentGates[core] = (gate, entry.Waiting + 1);
            }
         }

         bool enteredUser = false;
         bool enteredGlobal = false;

         try
         {
            if (gate is not null)
            {
               gate.Wait(cancellationToken);

               enteredUser = true;
            }

            SegmentSlots.Wait(cancellationToken);

            enteredGlobal = true;

            byte[]? output = FFmpeg(Executable, arguments, timeout, true, Logger, cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
               Logger.LogDebug("Segment {} Of {} Not Generated, Because: The Request Was Cancelled", sequence, FullPath);
               return null;
            }

            if (output is null || output.Length == 0)
            {
               Logger.LogWarning("Segment {} Of {} Could Not Be Generated", sequence, FullPath);
               return null;
            }

            return output;
         }
         catch (OperationCanceledException)
         {
            Logger.LogDebug("Segment {} Of {} Not Generated, Because: The Request Was Cancelled", sequence, FullPath);
            return null;
         }
         catch (Exception e)
         {
            Logger.LogWarning("Segment {} Of {} Could Not Be Generated, Because: {}", sequence, FullPath, e.Message);
            return null;
         }
         finally
         {
            if (enteredGlobal) SegmentSlots.Release();

            if (enteredUser) gate!.Release();

            if (gate is not null)
            {
               lock (SegmentGates)
               {
                  if (SegmentGates.TryGetValue(core, out var entry))
                  {
                     if (entry.Waiting <= 1) SegmentGates.Remove(core);
                     else SegmentGates[core] = (entry.Gate, entry.Waiting - 1);
                  }
               }
            }
         }
      }

      #endregion // Video File Operations
   }
}
