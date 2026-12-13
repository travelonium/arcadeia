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
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using Arcadeia.Configuration;
using Arcadeia.Solr;

// For more information on enabling MVC for empty projects, visit https://go.microsoft.com/fwlink/?LinkID=397860

namespace Arcadeia.Controllers
{
   [ApiController]
   [Route("api/[controller]")]
   public partial class PreviewController(ILogger<MediaContainer> logger,
                                          IServiceProvider services,
                                          IOptionsMonitor<Settings> settings,
                                          IThumbnailsDatabase thumbnailsDatabase,
                                          IMediaLibrary mediaLibrary) : Controller
   {
      private readonly IServiceProvider _services = services;
      private readonly IMediaLibrary _mediaLibrary = mediaLibrary;
      private readonly IOptionsMonitor<Settings> _settings = settings;
      private readonly ILogger<MediaContainer> _logger = logger;
      private readonly IThumbnailsDatabase _thumbnailsDatabase = thumbnailsDatabase;

      [GeneratedRegex(@"(?:\w.*)=0-(?:\d*)?")]
      private static partial Regex RangeRegex();

      #region Constants

      #endregion // Constants

      // GET: /api/preview/video/{id}/{name}
      [HttpGet]
      [Route("video/{id}/{name}")]
      public IActionResult Video(string id, string name)
      {
         // What's hidden from the user, or left in their index of a folder that's no longer theirs, isn't served
         if (_mediaLibrary.Find(id) is null) return NotFound();

         using VideoFile videoFile = new(_logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, id: id);

         // Increment the Views only if this is the first ranged request or not ranged at all
         if (Request.Headers.TryGetValue("Range", out var range) && !string.IsNullOrEmpty(range))
         {
            // Does the range header contain bytes=0- or similar?
            if (RangeRegex().Match(range.ToString()).Success)
            {
               videoFile.Views += 1;
               videoFile.DateAccessed = DateTime.UtcNow;
            }
         }
         else
         {
            videoFile.Views += 1;
            videoFile.DateAccessed = DateTime.UtcNow;
         }

         if (string.IsNullOrEmpty(videoFile.FullPath) || (videoFile.Name != name) || (!videoFile.Exists()))
         {
            videoFile.Skipped = true;

            return NotFound();
         }

         return PhysicalFile(videoFile.FullPath, "application/octet-stream", true);
      }

      // GET: /api/preview/photo/{id}/{name}
      [HttpGet]
      [Route("photo/{id}/{name}")]
      public IActionResult Photo(string id, string name, [FromQuery] int width = 0, [FromQuery] int height = 0)
      {
         // What's hidden from the user, or left in their index of a folder that's no longer theirs, isn't served
         if (_mediaLibrary.Find(id) is null) return NotFound();

         using PhotoFile photoFile = new(_logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, id: id);

         if ((photoFile.Name != name) || (!photoFile.Exists()))
         {
            photoFile.Skipped = true;

            return NotFound();
         }

         photoFile.Views += 1;
         photoFile.DateAccessed = DateTime.UtcNow;

         var fileContents = photoFile.Preview(width, height, photoFile.Extension switch
         {
            ".gif" => ImageMagick.MagickFormat.Gif,
            ".webp" => ImageMagick.MagickFormat.WebP,
            ".png" or ".bmp" or ".tiff" or ".tga" => ImageMagick.MagickFormat.Png,
            _ => ImageMagick.MagickFormat.Jpeg
         });

         if (fileContents == null)
         {
            return NotFound();
         }

         var contentType = photoFile.Extension switch
         {
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".png" or ".bmp" or ".tiff" or ".tga" => "image/png",
            _ => "image/jpeg"
         };

         // This is a per-caller response (the id is resolved in the caller's own library), so it must
         // not be stored by a shared cache or reused for another person on the same browser. Without
         // this the bundled proxy's by-type expiry would mark it fresh for a year.
         Response.Headers.CacheControl = "private, no-cache";

         return File(fileContents, contentType);
      }

      // GET: /api/preview/video/{id}/{quality}.m3u8?start={seconds}
      /// <summary>
      /// A playlist of a video: the master one or that of a quality. The time the player starts at,
      /// if given, is passed on from the master playlist to those of the qualities, which tell the
      /// player to load the segments from it rather than from the first one.
      /// </summary>
      [HttpGet]
      [Route("video/{id}/{quality}.m3u8")]
      public IActionResult Stream(string id, string quality, [FromQuery] double? start = null)
      {
         // What's hidden from the user, or left in their index of a folder that's no longer theirs, isn't served
         if (_mediaLibrary.Find(id) is null) return NotFound();

         using VideoFile videoFile = new(_logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, id: id);

         // A video is opened with its master playlist, then the playlist of each quality it's
         // played in is asked for, which are all the one view of it
         if (quality.Equals("master", StringComparison.OrdinalIgnoreCase))
         {
            videoFile.Views += 1;
            videoFile.DateAccessed = DateTime.UtcNow;
         }

         if (!videoFile.Exists())
         {
            videoFile.Skipped = true;

            return NotFound();
         }

         return quality.ToLower() switch
         {
            "master" => Content(videoFile.GeneratePlaylist(start), "application/x-mpegURL", Encoding.UTF8),
            "240p" or "240" or "360p" or "360" or "480p" or "480" or "720p" or "720" or "1080p" or "1080" or "4k" or "2160" or "2160p" => Content(videoFile.GeneratePlaylist(_settings.CurrentValue.Streaming.Segments.Duration, quality, start), "application/x-mpegURL", Encoding.UTF8),
            _ => Content(videoFile.GeneratePlaylist(_settings.CurrentValue.Streaming.Segments.Duration, "", start), "application/x-mpegURL", Encoding.UTF8),
         };
      }

      // GET: /api/preview/video/{id}/subtitles.vtt
      [HttpGet]
      [Route("video/{id}/subtitles.vtt")]
      public IActionResult Subtitles(string id)
      {
         // What's hidden from the user, or left in their index of a folder that's no longer theirs, isn't served
         if (_mediaLibrary.Find(id) is null) return NotFound();

         using VideoFile videoFile = new(_logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, id: id);

         string? subtitles = videoFile.GenerateSubtitles();

         if (string.IsNullOrEmpty(subtitles)) return NotFound();

         return Content(subtitles, "text/vtt", Encoding.UTF8);
      }

      // GET: /api/preview/video/{id}/subtitles/{index}.vtt
      [HttpGet]
      [Route("video/{id}/subtitles/{index}.vtt")]
      public async Task<IActionResult> EmbeddedSubtitle(string id, int index)
      {
         string? path = VideoPath(id);

         if (path == null) return NotFound();

         var ffmpeg = _settings.CurrentValue.FFmpeg;

         byte[]? subtitle = await VideoFile.ReadEmbeddedSubtitleAsync(
            path, index,
            Tools.Executable(ffmpeg.Path, "ffmpeg"),
            Tools.Executable(ffmpeg.Path, "ffprobe"),
            ffmpeg.TimeoutMilliseconds, _logger, HttpContext.RequestAborted);

         if (subtitle is null || subtitle.Length == 0) return NotFound();

         return File(subtitle, "text/vtt; charset=utf-8");
      }

      // GET: /api/preview/video/{id}/subtitles/embedded.json
      /// <summary>
      /// The subtitles in a video the player can show, as the video has them now, with the titles
      /// that tell two of a language apart, which aren't kept of the scan.
      /// </summary>
      [HttpGet]
      [Route("video/{id}/subtitles/embedded.json")]
      [Produces("application/json")]
      public ActionResult<List<Models.SubtitleTrack>> EmbeddedSubtitles(string id)
      {
         string? path = VideoPath(id);

         if (path == null) return NotFound();

         var ffmpeg = _settings.CurrentValue.FFmpeg;

         return VideoFile.ProbeSubtitleTracks(path, Tools.Executable(ffmpeg.Path, "ffprobe"), ffmpeg.TimeoutMilliseconds, _logger);
      }

      /// <summary>
      /// The full path of a video of the library, of the index alone, without a VideoFile made of
      /// it, which would be saved again once it's disposed of, or nothing when there's none.
      /// </summary>
      private string? VideoPath(string id)
      {
         var container = _mediaLibrary.Find(id);

         if ((container?.Type != MediaContainerType.Video.ToString()) || (container.FullPath == null) || !System.IO.File.Exists(container.FullPath)) return null;

         return container.FullPath;
      }

      // GET: /api/preview/video/{id}/subtitles.json
      /// <summary>
      /// The subtitles beside a video the player can show, each of a file of its own.
      /// </summary>
      [HttpGet]
      [Route("video/{id}/subtitles.json")]
      [Produces("application/json")]
      public ActionResult<List<Models.SubtitleStream>> ExternalSubtitles(string id)
      {
         string? path = VideoPath(id);

         if (path == null) return NotFound();

         return MediaMetadata.FindPlayableSubtitles(path);
      }

      // GET: /api/preview/video/{id}/subtitles/external/{file}
      /// <summary>
      /// A subtitle beside a video, of the name it was listed by, in WebVTT.
      /// </summary>
      [HttpGet]
      [Route("video/{id}/subtitles/external/{file}")]
      public IActionResult ExternalSubtitle(string id, string file)
      {
         string? path = VideoPath(id);

         if (path == null) return NotFound();

         string executable = Tools.Executable(_settings.CurrentValue.FFmpeg.Path, "ffmpeg");
         string? subtitle = MediaMetadata.ReadSubtitle(path, file, executable, _settings.CurrentValue.FFmpeg.TimeoutMilliseconds, _logger);

         if (string.IsNullOrEmpty(subtitle)) return NotFound();

         return Content(subtitle, "text/vtt", Encoding.UTF8);
      }

      // GET: /api/preview/video/{id}/{sequence}.ts
      [HttpGet]
      [Route("video/{id}/{sequence}.ts")]
      public IActionResult Segment(string id, int sequence)
      {
         // What's hidden from the user, or left in their index of a folder that's no longer theirs, isn't served
         if (_mediaLibrary.Find(id) is null) return NotFound();

         using VideoFile videoFile = new(_logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, id: id);

         if (!videoFile.Exists())
         {
            videoFile.Skipped = true;

            return NotFound();
         }

         byte[]? segment = videoFile.GenerateSegments("", sequence, _settings.CurrentValue.Streaming.Segments.Duration, 1, out var outcome, HttpContext.RequestAborted);

         return SegmentResult(segment, outcome, sequence);
      }

      // GET: /api/preview/video/{id}/{quality}/{sequence}.ts
      [HttpGet]
      [Route("video/{id}/{quality}/{sequence}.ts")]
      public IActionResult Segment(string id, string quality, int sequence)
      {
         // What's hidden from the user, or left in their index of a folder that's no longer theirs, isn't served
         if (_mediaLibrary.Find(id) is null) return NotFound();

         using VideoFile videoFile = new(_logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, id: id);

         if (!videoFile.Exists())
         {
            videoFile.Skipped = true;

            return NotFound();
         }

         byte[]? segment = videoFile.GenerateSegments(quality, sequence, _settings.CurrentValue.Streaming.Segments.Duration, 1, out var outcome, HttpContext.RequestAborted);

         return SegmentResult(segment, outcome, sequence);
      }

      /// <summary>
      /// The answer to a request for a segment of a video: the segment, that the video has none
      /// of that number, nothing to a player that gave the request up, or that it failed.
      /// </summary>
      private IActionResult SegmentResult(byte[]? segment, VideoFile.SegmentOutcome outcome, int sequence)
      {
         return outcome switch
         {
            VideoFile.SegmentOutcome.Generated when segment is not null => File(segment, "video/mp2t", true),
            VideoFile.SegmentOutcome.NoSuchSegment => NotFound(),
            VideoFile.SegmentOutcome.Cancelled => new EmptyResult(),
            _ => Problem(detail: $"Segment {sequence} of the video could not be generated.", statusCode: StatusCodes.Status500InternalServerError),
         };
      }
   }
}
