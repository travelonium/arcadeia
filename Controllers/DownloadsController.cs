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

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Arcadeia.Configuration;
using Arcadeia.Security;
using Arcadeia.Services;

namespace Arcadeia.Controllers
{
   /// <summary>
   /// The URL downloads of the caller. Not under /api/library, where every path past it may be one of
   /// the library, such as a folder named "upload".
   /// </summary>
   [ApiController]
   [Route("api/[controller]")]
   public class DownloadsController(IServiceProvider services, IMediaLibrary mediaLibrary, IOptionsMonitor<Settings> settings, ILogger<MediaContainer> logger) : Controller
   {
      private readonly IServiceProvider _services = services;
      private readonly IMediaLibrary _mediaLibrary = mediaLibrary;
      private readonly IOptionsMonitor<Settings> _settings = settings;
      private readonly ILogger<MediaContainer> _logger = logger;

      // GET: /api/downloads?url=...&path=...
      /// <summary>
      /// Where the caller's download of a URL into a folder is at, for a page that lost its progress,
      /// e.g. by being closed: whether it's still running, or how it ended. When that's no longer known,
      /// as the server was restarted since, a file of the library downloaded from the URL tells it made it.
      /// </summary>
      /// <param name="url">The URL downloaded.</param>
      /// <param name="path">The folder it was downloaded to.</param>
      /// <returns>The state, one of running, succeeded, skipped, failed or cancelled, with the reason or the file; 404 when nothing's known of it.</returns>
      [HttpGet]
      [Produces("application/json")]
      public IActionResult Status([FromQuery] string url, [FromQuery] string path)
      {
         if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(path)) return BadRequest();

         if (!_mediaLibrary.IsWritable(path, User.IsPrivileged(_settings.CurrentValue))) return NotFound();

         IDownloadService? downloadService = _services.GetService<IDownloadService>();

         if (downloadService == null) return Problem(title: "Download service is unavailable.");

         var owner = _mediaLibrary.Core;

         if (downloadService.Running(owner, url, path)) return Ok(new DownloadService.Outcome("running"));

         var outcome = downloadService.Recall(owner, url, path);

         if (outcome != null) return Ok(outcome);

         // A file downloaded from the URL is kept with it, the address of its page if it differs
         var found = LibraryController.FindExistingUrl(_mediaLibrary, url, _logger);

         if (found == null) return NotFound();

         // In the folder it was to go to it's the download itself, elsewhere it was in the library already
         if (found.Path != path) return Ok(new DownloadService.Outcome(DownloadService.Outcome.Skipped, Name: found.Name, Path: found.Path, FullPath: found.FullPath));

         // When it was added tells the page whether it's of the attempt it asks after or of an earlier
         // one, such as the file a download forced again was to replace
         return Ok(new DownloadService.Outcome(DownloadService.Outcome.Succeeded, Name: found.Name, Path: found.Path, FullPath: found.FullPath, EndedAt: Utc(found.DateAdded ?? found.DateModified)));
      }

      /// <summary>A date of the index, which is in UTC whatever it's read as.</summary>
      internal static DateTime? Utc(DateTime? date) => date switch
      {
         null => null,
         { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
         { } other => DateTime.SpecifyKind(other, DateTimeKind.Utc),
      };

      // DELETE: /api/downloads?url=...&path=...
      /// <summary>
      /// Cancel the caller's own download of a URL into a folder, be it looking the URL up or
      /// downloading it, which stops yt-dlp and ends its request telling it was cancelled.
      /// </summary>
      /// <param name="url">The URL being downloaded.</param>
      /// <param name="path">The folder it's being downloaded to.</param>
      /// <returns>204 when cancelled, 409 when its file is being added to the library already, 404 when there's no such download.</returns>
      [HttpDelete]
      public IActionResult Cancel([FromQuery] string url, [FromQuery] string path)
      {
         if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(path)) return BadRequest();

         // Only where the caller may download to, as the upload itself checks
         if (!_mediaLibrary.IsWritable(path, User.IsPrivileged(_settings.CurrentValue))) return NotFound();

         IDownloadService? downloadService = _services.GetService<IDownloadService>();

         if (downloadService == null) return Problem(title: "Download service is unavailable.");

         // Only the caller's own downloads, as they're tracked by the library core of the user
         return downloadService.Cancel(_mediaLibrary.Core, url, path) switch
         {
            DownloadService.Cancellation.Cancelled => NoContent(),
            DownloadService.Cancellation.TooLate => Conflict(new { message = "It's being added to the library already." }),
            _ => NotFound(),
         };
      }
   }
}
