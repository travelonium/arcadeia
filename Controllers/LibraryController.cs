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

using System.Net;
using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Arcadeia.Configuration;
using Arcadeia.Services;
using Arcadeia.Solr;

// For more information on enabling MVC for empty projects, visit https://go.microsoft.com/fwlink/?LinkID=397860

using Arcadeia.Security;

namespace Arcadeia.Controllers
{
   [ApiController]
   [Route("api/[controller]")]
   public class LibraryController(IServiceProvider services,
                                  IMediaLibrary mediaLibrary,
                                  IOptionsMonitor<Settings> settings,
                                  IThumbnailsDatabase thumbnailsDatabase,
                                  NotificationService notificationService,
                                  ILogger<MediaContainer> logger) : Controller
   {
      private readonly IServiceProvider _services = services;
      private readonly IMediaLibrary _mediaLibrary = mediaLibrary;
      private readonly IOptionsMonitor<Settings> _settings = settings;
      private readonly IThumbnailsDatabase _thumbnailsDatabase = thumbnailsDatabase;
      private readonly NotificationService _notificationService = notificationService;
      private readonly ILogger<MediaContainer> _logger = logger;

      // A URL download runs for its whole duration (it deliberately outlives an abandoned request so a
      // reloaded page can rejoin it), so these bound how many run at once: a small number across all
      // users, and fewer per user so one user can't take them all. A full gate refuses rather than
      // queues. Keyed by library core, which is the user.
      private static int _downloads;
      private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _downloadsPerUser = new();

      public record CreateFolderRequest(string? Name);

      private static async Task WriteAsync(HttpResponse response, string text)
      {
         await response.WriteAsync(text);
         await response.Body.FlushAsync();
      }

      private static string RemoveEmojis(string fileName)
      {
         var result = new System.Text.StringBuilder();

         foreach (var character in fileName)
         {
            // Only include characters within the Basic Multilingual Plane (BMP)
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category != UnicodeCategory.OtherSymbol && !char.IsSurrogate(character))
            {
               result.Append(character);
            }
         }

         return result.ToString();
      }

      private static string RemoveSpaces(string fileName)
      {
         // Normalize spaces in the file name
         fileName = Regex.Replace(fileName, @"\s+", " ");

         // Split into components (name and extension)
         string name = Path.GetFileNameWithoutExtension(fileName);
         string extension = Path.GetExtension(fileName);

         // Trim each component and join back
         return $"{name.Trim()}{extension.Trim()}";
      }

      private static string GetUniqueFileName(string path, string fileName, bool absolute = true)
      {
         fileName = RemoveSpaces(RemoveEmojis(fileName));

         if (!System.IO.File.Exists(Path.Combine(path, fileName)))
         {
            return absolute ? Path.Combine(path, fileName) : fileName;
         }

         // Extract the file extension and base name
         var extension = Path.GetExtension(fileName);
         var name = Path.GetFileNameWithoutExtension(fileName);

         // Regex pattern to identify existing index suffix
         Regex pattern = new(@"(.*)(\s+\(\d+\))");
         var match = pattern.Match(name);

         if (match.Success)
         {
            // Remove the existing index suffix if present
            name = match.Groups[1].Value;
         }

         // Find a unique file name by incrementing the index
         for (int i = 1; i < Int32.MaxValue; i++)
         {
            if (!System.IO.File.Exists(Path.Combine(path, $"{name}({i}){extension}")) &&
                !System.IO.File.Exists(Path.Combine(path, $"{name} ({i}){extension}")))
            {
               // Return the unique file name
               return absolute ? Path.Combine(path, $"{name} ({i}){extension}") : $"{name} ({i}){extension}";
            }
         }

         throw new InvalidOperationException("Unable to generate a unique file name.");
      }

      internal static string GetUniqueFolderName(string path, string name)
      {
         bool Exists(string candidate) => Directory.Exists(Path.Combine(path, candidate)) || System.IO.File.Exists(Path.Combine(path, candidate));

         if (!Exists(name)) return name;

         // Find a unique folder name by incrementing the index
         for (int i = 1; i < Int32.MaxValue; i++)
         {
            if (!Exists($"{name} ({i})")) return $"{name} ({i})";
         }

         throw new InvalidOperationException("Unable to generate a unique folder name.");
      }

      internal static bool IsNameValid(string? name)
      {
         return !string.IsNullOrWhiteSpace(name) &&
                name != "." && name != ".." &&
                name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                name.IndexOfAny(['/', '\\']) < 0;
      }

      /// <summary>
      /// Whether the caller may change what's at a path: it's to be in their library, and in
      /// their home unless they're an admin, as the folders assigned to a user may be of others too.
      /// </summary>
      private bool IsPathAllowed(string path)
      {
         return _mediaLibrary.IsWritable(path, User.IsPrivileged(_settings.CurrentValue));
      }

      /// <summary>The user to tell of what's done for the caller.</summary>
      private string? Caller => _mediaLibrary.Folders.Owner;

      /// <summary>
      /// Reset what the UI is not allowed to update of a file or a folder to what is stored of it. The
      /// UI doesn't even have all of it, as the transcript of a video is left out of what it's given
      /// for being large, so what it sends back for a rename or a flag would otherwise replace it
      /// with nothing.
      /// </summary>
      /// <param name="modified">The file or the folder as the UI has sent it.</param>
      /// <param name="stored">The file or the folder as it's stored.</param>
      public static void KeepStored(Models.MediaContainer modified, Models.MediaContainer stored)
      {
         // Read from the file itself by the server, never the client's to set: the checksum keys the
         // shared thumbnails store, and the duration sizes the generated playlist.
         modified.Size = stored.Size;
         modified.Checksum = stored.Checksum;
         modified.Duration = stored.Duration;
         modified.Width = stored.Width;
         modified.Height = stored.Height;
         modified.Views = stored.Views;
         modified.Transcript = stored.Transcript;
         modified.TranscriptLanguage = stored.TranscriptLanguage;
         modified.TranscriptSegments = stored.TranscriptSegments;
         modified.Subtitles = stored.Subtitles;
         modified.ThumbnailsId = stored.ThumbnailsId;
         modified.Fingerprint = stored.Fingerprint;
         modified.Sharpness = stored.Sharpness;
         modified.Url = stored.Url;
         modified.Location = stored.Location;
         modified.Located = stored.Located;
         modified.City = stored.City;
         modified.Region = stored.Region;
         modified.Country = stored.Country;
      }

      // PATCH: /api/library/{path}
      [HttpPatch]
      [Route("{*path}")]
      [Produces("application/json")]
      public IActionResult Patch([FromBody] Models.MediaContainer modified, string path = "")
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            return Problem(title: "Permission Denied", detail: "The library is read-only.", statusCode: 403);
         }

         path = Platform.Separator.Path + path;

         // What a user makes of a file of theirs, such as a favorite, is kept in their own index,
         // so it's allowed of anything in their library. Renaming and moving are another matter.
         if (!_mediaLibrary.Contains(path)) {
            return Problem(title: "Bad Request", detail: "The path is invalid or inaccessible.", statusCode: 400);
         }

         try
         {
            if ((!System.IO.Directory.Exists(path) && !System.IO.File.Exists(path)) || string.IsNullOrEmpty(modified.Id) || string.IsNullOrEmpty(modified.Type))
            {
               return NotFound(new
               {
                  message = "File or folder not found."
               });
            }

            // It's of the library of whoever asks, and not hidden from them, whatever the path says
            var stored = _mediaLibrary.Find(modified.Id);

            if (stored is null)
            {
               return NotFound(new
               {
                  message = "File or folder not found."
               });
            }

            // It is what it's stored as, which no request changes: a folder told to be a file, or
            // spelled in a way of its own, would have been taken to be somewhere else than it is.
            if (!Enum.TryParse<MediaContainerType>(modified.Type, true, out var kind) || !Enum.IsDefined(kind) ||
                !Enum.TryParse<MediaContainerType>(stored.Type, true, out var storedKind) || kind != storedKind)
            {
               return Problem(title: "Bad Request", detail: "The type can't be changed.", statusCode: 400);
            }

            modified.Type = kind.ToString();

            var type = kind.ToType();

            if (type == null) return StatusCode((int)HttpStatusCode.InternalServerError, new
            {
               message = "Failed to instantiate the MediaContainer instance."
            });

            // Create the parent container of the right type.
            using IMediaContainer? mediaContainer = Activator.CreateInstance(type, _logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, modified.Id, null, null) as IMediaContainer;

            if (mediaContainer == null) return StatusCode((int)HttpStatusCode.InternalServerError, new
            {
               message = "Failed to instantiate the MediaContainer instance."
            });

            // Validate the destination of a possible rename before the container acts upon it.
            var moved = modified.Name != mediaContainer.Name || modified.Path != mediaContainer.Path;

            if (moved)
            {
               // It's the file or the folder itself that's renamed or moved, wherever the request says it is
               if (string.IsNullOrEmpty(mediaContainer.FullPath) || !IsPathAllowed(mediaContainer.FullPath))
               {
                  return Problem(title: "Permission Denied", detail: "It can't be renamed or moved from where it is.", statusCode: 403);
               }

               if (!IsNameValid(modified.Name) || string.IsNullOrEmpty(modified.Path) || !IsPathAllowed(Path.Combine(modified.Path, modified.Name!)))
               {
                  return Problem(title: "Bad Request", detail: "The name or path is invalid.", statusCode: 400);
               }

               var destination = Path.Combine(modified.Path, modified.Name!);

               if ((Directory.Exists(destination) || System.IO.File.Exists(destination)) &&
                   !string.Equals(destination, mediaContainer.FullPath?.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase))
               {
                  return Problem(title: "Already Exists", detail: "A file or folder with the same name already exists.", statusCode: 409);
               }
            }

            // Reset what the UI is not allowed to update to its currently stored value.
            KeepStored(modified, mediaContainer.Model);

            var before = mediaContainer.FullPath;

            // Update the container with the modified version.
            mediaContainer.Model = modified;

            // What's hidden of it from the users stays hidden where it has gone, which is somewhere
            // else only when it was renamed or moved, and that was checked above
            if (moved && !string.IsNullOrEmpty(before) && !string.IsNullOrEmpty(mediaContainer.FullPath) &&
                LibraryPaths.Normalize(before) != LibraryPaths.Normalize(mediaContainer.FullPath))
            {
               _services.GetService<Services.RestrictionService>()?.MoveAsync(before, mediaContainer.FullPath).GetAwaiter().GetResult();
            }

            return Ok(mediaContainer?.Model);
         }
         catch (Exception ex)
         {
            return StatusCode((int)HttpStatusCode.InternalServerError, new
            {
               message = ex.Message
            });
         }
      }

      // DELETE: /api/library/{path}
      /// <summary>
      /// Delete a media file (folders are not supported).
      /// </summary>
      /// <param name="path">The path to the file to delete.</param>
      /// <param name="permanent">If true, permanently delete the file. Otherwise, send to recycle bin.</param>
      /// <returns></returns>
      [HttpDelete]
      [Route("{*path}")]
      [Produces("application/json")]
      public IActionResult Delete(string path = "", [FromQuery] bool permanent = true)
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            return Problem(title: "Permission Denied", detail: "The library is read-only.", statusCode: 403);
         }

         path = Platform.Separator.Path + path;

         if (!IsPathAllowed(path))
         {
            return Problem(title: "Bad Request", detail: "The path is invalid or inaccessible.", statusCode: 400);
         }

         if (!permanent)
         {
            return Problem(title: "Bad Request", detail: "Deleting files to recycle bin is not supported.", statusCode: 400);
         }

         try
         {
            if (Directory.Exists(path))
            {
               return Problem(title: "Bad Request", detail: "Cannot delete folders. Only files are supported.", statusCode: 400);
            }

            if (!System.IO.File.Exists(path))
            {
               return NotFound(new { message = "File not found.", path });
            }

            using MediaFile mediaFile = new(_logger, _services, _settings, _thumbnailsDatabase, _mediaLibrary, null, path, null);

            mediaFile.Delete(permanent);

            if (!System.IO.File.Exists(path))
            {
               // What was set on it is of no use once it's gone
               _services.GetService<Users.IRestrictionStore>()?.RemoveUnder(path);

               return NoContent();
            }
         }
         catch (UnauthorizedAccessException)
         {
            return Problem(title: "Permission Denied", detail: "Access to the file or folder is denied.", statusCode: 403);
         }
         catch (Exception ex)
         {
            return Problem(title: "Delete Failed", detail: ex.Message, statusCode: 500);
         }

         return Problem(title: "Delete Failed", detail: "Failed to delete the file.", statusCode: 500);
      }

      // POST: /api/library/{path}
      /// <summary>
      /// Upload a file choosing what's done when one of the same name is in its folder already.
      /// </summary>
      /// <param name="files">List of files to upload.</param>
      /// <param name="path">The directory where the files shall be uploaded to.</param>
      /// <param name="conflict">What's done with a file of the name of one already in its folder, which is rejected unless told otherwise.</param>
      /// <returns></returns>
      [HttpPost]
      [Route("{*path}")]
      [Produces("application/json")]
      [RequestSizeLimit(10L * 1024 * 1024 * 1024)]
      [RequestFormLimits(MultipartBodyLengthLimit = 10L * 1024 * 1024 * 1024)]
      public async Task<IActionResult> Post(List<IFormFile> files, string path = "", [FromQuery] UploadConflict conflict = UploadConflict.Reject)
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            return Problem(title: "Permission Denied", detail: "The library is read-only.", statusCode: 403);
         }

         path = Platform.Separator.Path + path;

         if (!IsPathAllowed(path)) {
            return Problem(title: "Bad Request", detail: "The path is invalid or inaccessible.", statusCode: 400);
         }

         long size = files.Sum(file => file.Length);
         var result = new List<Models.MediaContainer>();

         if (!System.IO.Directory.Exists(path))
         {
            try
            {
               System.IO.Directory.CreateDirectory(path);
            }
            catch (Exception ex)
            {
               _logger.LogWarning("Failed To Create Path: {}, Because: {}", path, ex.Message);
               _logger.LogDebug("{}", ex.ToString());

               return Problem(title: "Path Creation Failed", detail: "Failed to create the destination path.", statusCode: 500);
            }
         }

         foreach (var file in files)
         {
            // The name is what the client says it is, so only the last part of it is taken, and
            // what's written is to be in the folder that's been checked and nowhere else. A backslash
            // is a name character where it isn't a separator, so a name with one is refused below
            // rather than cut down to a different name that could replace an unrelated file.
            var name = Path.GetFileName(file.FileName ?? string.Empty);

            if (!IsNameValid(name))
            {
               if (files.Count == 1)
               {
                  return Problem(title: "Bad Request", detail: "The file name is invalid.", statusCode: 400);
               }
               else continue;
            }

            var fullPath = Path.Combine(path, name);

            if (!IsPathAllowed(fullPath))
            {
               if (files.Count == 1)
               {
                  return Problem(title: "Bad Request", detail: "The path is invalid or inaccessible.", statusCode: 400);
               }
               else continue;
            }

            var patterns = _settings.CurrentValue.Scanner.IgnoredPatterns.Select(pattern => new Regex(pattern, RegexOptions.IgnoreCase)).ToList<Regex>();

            if (System.IO.File.Exists(fullPath))
            {
               if (conflict == UploadConflict.Overwrite)
               {
                  // It shall be overwritten then.
               }
               else if (conflict == UploadConflict.Rename)
               {
                  fullPath = GetUniqueFileName(path, name);
               }
               else
               {
                  if (files.Count == 1)
                  {
                     return Problem(title: "Already Exists", detail: "Destination file already exists.", statusCode: 409);
                  }
                  else continue;
               }
            }

            // Shouldn't the file name be ignored?
            if ((file.Length <= 0) || patterns.Any(pattern => pattern.IsMatch(fullPath) || pattern.IsMatch(name)))
            {
               _logger.LogDebug("File Ignored: {}", fullPath);

               if (files.Count == 1)
               {
                  return Problem(title: "Unsupported Media Type", detail: "Media file type is unsupported.", statusCode: 415);
               }
               else continue;
            }

            // Is the file a recognized media file?
            if (_mediaLibrary.GetMediaType(fullPath) == MediaContainerType.Unknown)
            {
               _logger.LogDebug("Unrecognized Media File Ignored: {}", fullPath);

               if (files.Count == 1)
               {
                  return Problem(title: "Unsupported Media Type", detail: "Media file type is unsupported.", statusCode: 415);
               }
               else continue;
            }

            // Write to a temporary file in the destination folder and move it over the target once
            // it is complete, so an existing file is replaced atomically rather than truncated in
            // place. Truncating a file while a native reader has it memory-mapped (image decoding,
            // the scanner, a thumbnail read) faults the whole process with SIGBUS, which managed
            // code can't catch. The name starts with a dot so the scanner and the watcher ignore it.
            var temporary = Path.Combine(path, "." + Guid.NewGuid().ToString("N") + ".upload");

            try
            {
               using (var stream = System.IO.File.Create(temporary))
               {
                  await file.CopyToAsync(stream);
               }

               System.IO.File.Move(temporary, fullPath, overwrite: true);

               _logger.LogInformation("File Uploaded: {}", fullPath);
            }
            catch (Exception ex)
            {
               try
               {
                  if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary);
               }
               catch (Exception cleanup)
               {
                  _logger.LogDebug("Failed To Remove A Temporary Upload: {}, Because: {}", temporary, cleanup.Message);
               }

               _logger.LogWarning("Failed To Copy: {}, Because: {}", file, ex.Message);
               _logger.LogDebug("{}", ex.ToString());

               if (files.Count == 1)
               {
                  return Problem(title: "Write Error", detail: "Error writing the file to the disk or network location.", statusCode: 403);
               }
               else continue;
            }

            // Process uploaded file...

            // Serialise the notifications and swallow a failed send: the callbacks run outside the
            // request's flow, so an async void (as Progress<float> posts) throwing on the thread pool
            // would end the process. A captured copy of the paths keeps late callbacks correct.
            var reportedPath = Path.Combine(path, name);
            var reportedFullPath = fullPath;
            OrderedAsyncProgress<float> processingProgress = new(async value =>
            {
               try { await _notificationService.ShowUploadProgressAsync(Caller, reportedPath, reportedFullPath, value); }
               catch (Exception ex) { _logger.LogDebug("Dropped An Upload Progress Notification: {}", ex.Message); }
            });

            try
            {
               // Add the file to the MediaLibrary.
               using MediaFile? newMediaFile = _mediaLibrary.InsertMediaFile(fullPath, processingProgress);

               if (newMediaFile != null) result.Add(newMediaFile.Model);
               else {
                  _logger.LogWarning("Failed To Insert: {}", file);
               }
            }
            catch (Exception ex)
            {
               _logger.LogWarning("Failed To Insert: {}, Because: {}", file, ex.Message);
               _logger.LogDebug("{}", ex.ToString());

               if (files.Count == 1)
               {
                  return Problem(detail: ex.Message, statusCode: 500);
               }
            }
         }

         return Ok(result);
      }

      // POST: /api/library/folder/{path}
      /// <summary>
      /// Create a new folder inside an existing folder.
      /// </summary>
      /// <param name="request">The optional name of the new folder. If omitted, a unique "New Folder" name is generated.</param>
      /// <param name="path">The directory where the new folder shall be created.</param>
      /// <returns>The MediaContainer of the newly created folder.</returns>
      [HttpPost]
      [Route("folder/{*path}")]
      [Produces("application/json")]
      public IActionResult CreateFolder([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CreateFolderRequest? request, string path = "")
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            return Problem(title: "Permission Denied", detail: "The library is read-only.", statusCode: 403);
         }

         path = Platform.Separator.Path + path;

         if (!IsPathAllowed(path))
         {
            return Problem(title: "Bad Request", detail: "The path is invalid or inaccessible.", statusCode: 400);
         }

         if (!Directory.Exists(path))
         {
            return Problem(title: "Not Found", detail: "The parent folder does not exist.", statusCode: 404);
         }

         var name = request?.Name?.Trim();

         if (string.IsNullOrEmpty(name))
         {
            name = GetUniqueFolderName(path, "New Folder");
         }
         else if (!IsNameValid(name))
         {
            return Problem(title: "Bad Request", detail: "The folder name is invalid.", statusCode: 400);
         }
         else if (Directory.Exists(Path.Combine(path, name)) || System.IO.File.Exists(Path.Combine(path, name)))
         {
            return Problem(title: "Already Exists", detail: "A file or folder with the same name already exists.", statusCode: 409);
         }

         var fullPath = Path.Combine(path, name);

         if (!IsPathAllowed(fullPath))
         {
            return Problem(title: "Bad Request", detail: "The path is invalid or inaccessible.", statusCode: 400);
         }

         try
         {
            Directory.CreateDirectory(fullPath);

            _logger.LogInformation("Folder Created: {}", fullPath);
         }
         catch (UnauthorizedAccessException)
         {
            return Problem(title: "Permission Denied", detail: "Access to the folder is denied.", statusCode: 403);
         }
         catch (Exception ex)
         {
            _logger.LogWarning("Failed To Create Folder: {}, Because: {}", fullPath, ex.Message);
            _logger.LogDebug("{}", ex.ToString());

            return Problem(title: "Folder Creation Failed", detail: "Failed to create the folder.", statusCode: 500);
         }

         try
         {
            // Add the folder to the MediaLibrary and make sure it's indexed before responding.
            using MediaFolder mediaFolder = _mediaLibrary.InsertMediaFolder(fullPath);

            mediaFolder.Save();

            return StatusCode((int)HttpStatusCode.Created, mediaFolder.Model);
         }
         catch (Exception ex)
         {
            _logger.LogWarning("Failed To Insert Folder: {}, Because: {}", fullPath, ex.Message);
            _logger.LogDebug("{}", ex.ToString());

            return Problem(title: "Folder Creation Failed", detail: ex.Message, statusCode: 500);
         }
      }

      // PUT: /api/library/{path}
      [HttpPut]
      [Route("{*path}")]
      [Produces("application/json")]
      [RequestSizeLimit(10L * 1024 * 1024 * 1024)]
      [RequestFormLimits(MultipartBodyLengthLimit = 10L * 1024 * 1024 * 1024)]
      public async Task<IActionResult> Put(List<IFormFile> files, string path = "")
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            return Problem(title: "Permission Denied", detail: "The library is read-only.", statusCode: 403);
         }

         return await Post(files, path, UploadConflict.Overwrite);
      }

      /// <summary>
      /// Pick the file a new one is a duplicate of among the files of the index with its checksum,
      /// which is any that isn't the new file itself and isn't deleted.
      /// </summary>
      /// <param name="candidates">The files of the index that have the checksum of the new file.</param>
      /// <param name="fullPath">The full path of the new file.</param>
      public static Models.MediaContainer? FindExisting(IEnumerable<Models.MediaContainer> candidates, string fullPath)
      {
         return candidates.FirstOrDefault(candidate =>
            !string.IsNullOrEmpty(candidate.FullPath) &&
            (candidate.FullPath != fullPath) &&
            !(candidate.Flags?.Contains("Deleted") ?? false));
      }

      /// <summary>
      /// Find a file of the library with the very content of a file that has just arrived and isn't
      /// in the index yet, if there's any.
      /// </summary>
      /// <param name="fullPath">The full path of the new file.</param>
      private Models.MediaContainer? FindExistingContent(string fullPath)
      {
         try
         {
            var solrIndexService = _mediaLibrary.Index;

            // A file that was in the library already has been overwritten, which is no duplicate.
            if (solrIndexService.Get("fullPath", fullPath).Count > 0) return null;

            string checksum;
            using (var stream = System.IO.File.OpenRead(fullPath))
            {
               if (stream.Length <= 0) return null;
               checksum = MediaFile.CalculateChecksum(stream);
            }

            var existing = FindExisting(solrIndexService.Get("checksum", checksum).Where(candidate => _mediaLibrary.Contains(candidate.FullPath)), fullPath);

            // The index may be behind the disk, so make sure the file is still there to stand in for the new one.
            return ((existing?.FullPath != null) && System.IO.File.Exists(existing.FullPath)) ? existing : null;
         }
         catch (Exception ex)
         {
            _logger.LogWarning("Failed To Look Up The Content Of: {}, Because: {}", fullPath, ex.Message);
            _logger.LogDebug("{}", ex.ToString());

            return null;
         }
      }

      /// <summary>
      /// Find a file of the library that was downloaded from a URL about to be downloaded, if there's
      /// any, which spares downloading it only to find its content in the library already.
      /// </summary>
      /// <param name="url">The URL about to be downloaded.</param>
      private Models.MediaContainer? FindExistingUrl(string url)
      {
         try
         {
            var solrIndexService = _mediaLibrary.Index;

            // The index may be behind the disk, so only a file that's still there stands in for the URL.
            var candidates = solrIndexService.Get("url", url).Where(candidate => (candidate.FullPath != null) && _mediaLibrary.Contains(candidate.FullPath) && System.IO.File.Exists(candidate.FullPath));

            return FindExisting(candidates, string.Empty);
         }
         catch (Exception ex)
         {
            _logger.LogWarning("Failed To Look Up The URL: {}, Because: {}", url, ex.Message);
            _logger.LogDebug("{}", ex.ToString());

            return null;
         }
      }

      // GET: /api/library/upload
      /// <summary>
      /// Download a media file from a URL into the library.
      /// </summary>
      /// <param name="url">The URL to download the media file from.</param>
      /// <param name="path">The directory where the file shall be downloaded to.</param>
      /// <param name="conflict">What's done with a file of the name of one already in its folder, which is rejected unless told otherwise.</param>
      /// <param name="reupload">Unless true, the URL isn't downloaded when a file of the library was downloaded from its page already, and the file is removed again when its content turns out to be in the library already.</param>
      [HttpGet]
      [Route("upload")]
      public async Task Upload([FromQuery] String url, [FromQuery] string path, [FromQuery] UploadConflict conflict = UploadConflict.Reject, [FromQuery] bool reupload = false)
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            Response.StatusCode = 403;
            await WriteAsync(Response, "Failed: The library is read-only.\n");
            return;
         }

         if (string.IsNullOrWhiteSpace(url))
         {
            await WriteAsync(Response, "Failed: URL is required.\n");
            return;
         }

         // The URL is handed to yt-dlp, which would fetch whatever it names, the server's own
         // network included. Only http and https to a global address are allowed, so a signed-in
         // user can't turn the download into a request to an internal service.
         var (urlAllowed, urlReason) = await Security.UrlGuard.CheckAsync(url, _settings.CurrentValue.YtDlp.AllowPrivateNetworkTargets, HttpContext.RequestAborted);

         if (!urlAllowed)
         {
            await WriteAsync(Response, $"Failed: {urlReason}\n");
            return;
         }

         if (!IsPathAllowed(path)) {
            await WriteAsync(Response, "Failed: The destination path is inaccessible.\n");
            return;
         }

         IDownloadService? mediaFileDownloadService = _services.GetService<IDownloadService>();

         if (mediaFileDownloadService == null)
         {
            await WriteAsync(Response, "Failed: Download service is unavailable.\n");
            return;
         }

         // Take a download slot before anything is written, so a full gate can still answer 429. The
         // slot is held for the whole action -- look-up and download -- and released in the finally.
         var ytDlp = _settings.CurrentValue.YtDlp;
         string downloadCore = _mediaLibrary.Core;

         if (System.Threading.Interlocked.Increment(ref _downloads) > Math.Max(1, ytDlp.MaxConcurrentDownloads))
         {
            System.Threading.Interlocked.Decrement(ref _downloads);
            Response.StatusCode = 429;
            await WriteAsync(Response, "Failed: Too many downloads are in progress. Try again shortly.\n");
            return;
         }

         if (_downloadsPerUser.AddOrUpdate(downloadCore, 1, (_, count) => count + 1) > Math.Max(1, ytDlp.MaxConcurrentDownloadsPerUser))
         {
            _downloadsPerUser.AddOrUpdate(downloadCore, 0, (_, count) => count - 1);
            System.Threading.Interlocked.Decrement(ref _downloads);
            Response.StatusCode = 429;
            await WriteAsync(Response, "Failed: Too many of your downloads are in progress. Try again shortly.\n");
            return;
         }

         try
         {
            Response.ContentType = "text/event-stream";

            // Both reporters serialise their writes and swallow a write that loses the response: the
            // callbacks run outside the request's own flow (OrderedAsyncProgress queues them, and a
            // report can arrive after the request has ended), so an unguarded write to a disposed
            // response would throw with nothing to catch it and end the process. Progress<float>, used
            // here before, was worse still: it posts each callback to the thread pool as an async void.
            OrderedAsyncProgress<string> downloadingProgress = new(async value =>
            {
               try { await WriteAsync(Response, value); }
               catch (Exception ex) { _logger.LogDebug("Dropped A Download Progress Write: {}", ex.Message); }
            });

            OrderedAsyncProgress<float> processingProgress = new(async value =>
            {
               try { await WriteAsync(Response, $"Processing: {value:0.000}\n"); }
               catch (Exception ex) { _logger.LogDebug("Dropped A Processing Progress Write: {}", ex.Message); }
            });

            // A URL a file of the library was downloaded from isn't downloaded again only to be found so.
            Models.MediaContainer? downloaded = reupload ? null : FindExistingUrl(url);

            if (downloaded != null)
            {
               _logger.LogInformation("URL Skipped: {}, Already Downloaded As: {}", url, downloaded.FullPath);

               string downloadedJson = JsonSerializer.Serialize(new { name = downloaded.Name, path = downloaded.Path, fullPath = downloaded.FullPath });
               await WriteAsync(Response, $"Skipped: {downloadedJson}\n");

               return;
            }

            DownloadService.MediaInfo? info = await mediaFileDownloadService.GetMediaInfoAsync(url);
            string? fileName = info?.FileName;

            // The same page under another address, such as a short link or one with a start time added,
            // is only told apart by the address of the page the site gives it.
            string? webpageUrl = info?.WebpageUrl;

            if (!reupload && !string.IsNullOrEmpty(webpageUrl) && (webpageUrl != url))
            {
               downloaded = FindExistingUrl(webpageUrl);

               if (downloaded != null)
               {
                  _logger.LogInformation("URL Skipped: {}, Already Downloaded From: {}, As: {}", url, webpageUrl, downloaded.FullPath);

                  string downloadedJson = JsonSerializer.Serialize(new { name = downloaded.Name, path = downloaded.Path, fullPath = downloaded.FullPath });
                  await WriteAsync(Response, $"Skipped: {downloadedJson}\n");

                  return;
               }
            }

            if (fileName != null)
            {
               if (conflict == UploadConflict.Overwrite)
               {
                  // It shall be overwritten then.
               }
               else if (conflict == UploadConflict.Rename)
               {
                  fileName = GetUniqueFileName(path, fileName, false);
               }

               await WriteAsync(Response, $"Name: {fileName}\n");
            }
            else
            {
               fileName = "%(title)s.%(ext)s";
            }

            string? file = await mediaFileDownloadService.DownloadMediaFileAsync(url, path, downloadingProgress, fileName, conflict == UploadConflict.Overwrite);

            if (file != null)
            {
               // The content is only known now that the file is here, unlike that of an uploaded file.
               Models.MediaContainer? existing = reupload ? null : FindExistingContent(file);

               if (existing != null)
               {
                  System.IO.File.Delete(file);

                  _logger.LogInformation("File Skipped: {}, Already In The Library As: {}", file, existing.FullPath);

                  string existingJson = JsonSerializer.Serialize(new { name = existing.Name, path = existing.Path, fullPath = existing.FullPath });
                  await WriteAsync(Response, $"Skipped: {existingJson}\n");

                  return;
               }

               await WriteAsync(Response, $"Processing: {file}\n");
               using MediaFile? mediaFile = _mediaLibrary.InsertMediaFile(file, processingProgress);
               if (mediaFile != null)
               {
                  // Indexed along with the file when it's disposed of, as it's only known here. The address of
                  // the page is kept rather than the one given, for any other address of it to be found by.
                  mediaFile.Url = string.IsNullOrEmpty(webpageUrl) ? url : webpageUrl;
                  string mediaFileJson = JsonSerializer.Serialize(mediaFile.Model);
                  await WriteAsync(Response, $"Result: {mediaFileJson}\n");
               }
               else
               {
                  await WriteAsync(Response, "Failed: Failed to process the media file.\n");
               }
            }
            else
            {
               await WriteAsync(Response, "Failed: Media file downloading failed.\n");
            }
         }
         catch (DownloadService.FileAlreadyDownloadedException ex)
         {
            await WriteAsync(Response, $"Failed: {ex.Message}\n");
            _logger.LogError("Failed To Download URL: {}, Because: {}", url, ex.Message);
            _logger.LogDebug("{Exception}", ex.ToString());
         }
         catch (System.Exception ex)
         {
            await WriteAsync(Response, $"Failed: {ex.Message}\n");
            _logger.LogError("Failed To Download URL: {}, Because: {}", url, ex.Message);
            _logger.LogDebug("{Exception}", ex.ToString());
            throw;
         }
         finally
         {
            _downloadsPerUser.AddOrUpdate(downloadCore, 0, (_, count) => count - 1);
            System.Threading.Interlocked.Decrement(ref _downloads);
         }
      }

      [HttpHead]
      [Route("upload")]
      public IActionResult Uploading([FromQuery] String url, [FromQuery] string path)
      {
         IDownloadService? mediaFileDownloadService = _services.GetService<IDownloadService>();

         if (mediaFileDownloadService == null)
         {
            return Problem(title: "Download service is unavailable.");
         }

         bool downloading = mediaFileDownloadService.Downloading(url, path);

         return downloading ? Ok() : NotFound();
      }

      // GET: /api/library/metadata/{id}
      /// <summary>
      /// What a file of the library says of itself beyond what's indexed of it, read of the file when
      /// its details are shown. Nothing of the index is changed by it.
      /// </summary>
      [HttpGet]
      [Route("metadata/{id}")]
      [Produces("application/json")]
      public ActionResult<Models.MediaMetadata> Metadata(string id)
      {
         // Of the library of whoever asks alone
         Models.MediaContainer? container = _mediaLibrary.Find(id);

         if ((container?.FullPath == null) || !System.IO.File.Exists(container.FullPath))
         {
            return NotFound();
         }

         var metadata = new Models.MediaMetadata();

         if (container.Type == MediaContainerType.Photo.ToString())
         {
            metadata.Photo = MediaMetadata.ReadPhoto(container.FullPath);
         }
         else if (container.Type == MediaContainerType.Video.ToString())
         {
            string executable = Tools.Executable(_settings.CurrentValue.FFmpeg.Path, "ffprobe");
            metadata.Video = MediaMetadata.ReadVideo(container.FullPath, executable, _settings.CurrentValue.FFmpeg.TimeoutMilliseconds, _logger);

            // the subtitles beside the video, after the ones in it
            var subtitles = MediaMetadata.FindSubtitles(container.FullPath);

            if (subtitles.Count > 0)
            {
               metadata.Video ??= new Models.VideoMetadata();
               metadata.Video.Subtitles.AddRange(subtitles);
            }
         }

         // The place the location is named after, of the location just read, which is that of the
         // files that have yet to be read for it by a scan too
         var places = _services.GetService<IPlaceService>();

         if ((metadata.Photo is { Latitude: double latitude, Longitude: double longitude }) && (places?.Find(latitude, longitude) is MediaPlace place))
         {
            (metadata.Photo.City, metadata.Photo.Region, metadata.Photo.Country) = place;
         }

         if ((metadata.Video is { Latitude: double videoLatitude, Longitude: double videoLongitude }) && (places?.Find(videoLatitude, videoLongitude) is MediaPlace videoPlace))
         {
            (metadata.Video.City, metadata.Video.Region, metadata.Video.Country) = videoPlace;
         }

         return metadata;
      }

      /// <summary>
      /// Whether subtitles of its own are stored of a video, in which case it's those the player
      /// shows and the search reads, and a transcript of its speech would replace them in the search.
      /// </summary>
      /// <param name="subtitles">The subtitles stored of the video, a JSON array, if any.</param>
      internal static bool HasSubtitles(string? subtitles)
      {
         if (string.IsNullOrWhiteSpace(subtitles)) return false;

         try
         {
            using var document = System.Text.Json.JsonDocument.Parse(subtitles);

            return (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array) && (document.RootElement.GetArrayLength() > 0);
         }
         catch (System.Text.Json.JsonException)
         {
            return false;
         }
      }

      /// <summary>
      /// Where the speech transcript of a video is at, of what's stored of it and of what the
      /// transcription queue knows of it.
      /// </summary>
      /// <param name="progress">How far the transcription is, in percent, which is told of one that's running alone.</param>
      internal static Models.TranscriptStatus TranscriptStatusOf(Models.MediaContainer stored, TranscriptionState state, TranscriptOutcome? outcome, int? progress = null)
      {
         bool transcribed = !string.IsNullOrEmpty(stored.TranscriptSegments);

         static string camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

         return new Models.TranscriptStatus(
            Available: !HasSubtitles(stored.Subtitles),
            State: camel(state.ToString()),
            Transcribed: transcribed,
            Language: transcribed ? stored.TranscriptLanguage : null,
            Outcome: outcome is null ? null : camel(outcome.Value.ToString()),
            Progress: (state == TranscriptionState.Running) ? progress : null);
      }

      /// <summary>
      /// What's stored of a video whose file is there, or null of anything else.
      /// </summary>
      private Models.MediaContainer? StoredVideo(string id)
      {
         // Of the library of whoever asks alone
         Models.MediaContainer? container = _mediaLibrary.Find(id);

         if ((container?.FullPath == null) || (container.Type != MediaContainerType.Video.ToString()) || !System.IO.File.Exists(container.FullPath))
         {
            return null;
         }

         return container;
      }

      // GET: /api/library/transcript/{id}
      /// <summary>
      /// Where the speech transcript of a video is at: whether there's one, and whether one asked
      /// for is waiting or running.
      /// </summary>
      [HttpGet]
      [Route("transcript/{id}")]
      [Produces("application/json")]
      public ActionResult<Models.TranscriptStatus> Transcript(string id)
      {
         var stored = StoredVideo(id);

         if (stored == null) return NotFound();

         var queue = _services.GetRequiredService<ITranscriptionQueue>();
         var key = _mediaLibrary.Key(id);

         return TranscriptStatusOf(stored, queue.State(key), queue.Outcome(key), queue.Progress(key));
      }

      // POST: /api/library/transcript/{id}
      /// <summary>
      /// Asks for the speech of a video to be transcribed, whether transcription is enabled or not.
      /// It's done in the background, one video at a time, and may take many minutes: where it's at
      /// is told by GET.
      /// </summary>
      [HttpPost]
      [Route("transcript/{id}")]
      [Produces("application/json")]
      public ActionResult<Models.TranscriptStatus> Transcribe(string id)
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            return Problem(title: "Permission Denied", detail: "The library is read-only.", statusCode: 403);
         }

         var stored = StoredVideo(id);

         if (stored == null) return NotFound();

         if (HasSubtitles(stored.Subtitles))
         {
            return Problem(title: "Not Transcribed", detail: "The video has subtitles of its own, which are used instead of a transcript.", statusCode: 409);
         }

         var queue = _services.GetRequiredService<ITranscriptionQueue>();
         var key = _mediaLibrary.Key(id);

         queue.Demand(key);

         return Accepted(TranscriptStatusOf(stored, queue.State(key), queue.Outcome(key), queue.Progress(key)));
      }

      // GET: /api/library/clear/history
      [HttpGet]
      [Route("clear/history")]
      [Produces("application/json")]
      public IActionResult ClearHistory()
      {
         if (_settings.CurrentValue.Security.Library.ReadOnly)
         {
            return Problem(title: "Permission Denied", detail: "The library is read-only.", statusCode: 403);
         }

         var solrIndexService = _mediaLibrary.Index;
         if (solrIndexService.ClearHistory())
         {
            return Ok();
         }
         else
         {
            return Problem(title: "Clearing History Failed", detail: "Failed to clear the viewing history.", statusCode: 500);
         }
      }
   }
}
