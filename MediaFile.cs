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

using System.IO.Hashing;
using System.Globalization;
using Microsoft.Extensions.Options;
using Microsoft.VisualBasic.FileIO;
using Microsoft.AspNetCore.StaticFiles;
using Arcadeia.Configuration;
using Arcadeia.Services;

namespace Arcadeia
{
   public class MediaFile : MediaContainer
   {
      #region Fields

      /// <summary>
      /// Gets or sets the size of the file.
      /// </summary>
      /// <value>
      /// The file size in Int64.
      /// </value>
      public long Size { get; set; }

      /// <summary>
      /// Gets or sets the thumbnail(s) of the current media file.
      /// </summary>
      /// <value>
      /// The thumbnail(s).
      /// </value>
      public MediaFileThumbnails? Thumbnails { get; set; }

      /// <summary>
      /// What the thumbnails of the file are stored by when it isn't its id, which is what the
      /// file holds so they're shared with whoever else has it. See <see cref="KeyOfThumbnails"/>.
      /// </summary>
      public string? ThumbnailsId { get; set; }

      /// <summary>
      /// Where the thumbnails of the file were stored before, which is let go of once the index
      /// has been told where they are now.
      /// </summary>
      private string? _released;

      /// <summary>
      /// Gets the content type (MIME type) of the file.
      /// </summary>
      public string? ContentType
      {
         get
         {
            if (string.IsNullOrEmpty(FullPath)) return null;

            new FileExtensionContentTypeProvider().TryGetContentType(FullPath, out string? contentType);

            return contentType;
         }
      }

      /// <summary>
      /// Gets the file extension from its name.
      /// </summary>
      /// <value>
      /// The extension of the file excluding the dot.
      /// </value>
      public string? Extension
      {
         get
         {
            var extension = System.IO.Path.GetExtension(Name);

            if (string.IsNullOrEmpty(extension)) return null;
            if (string.IsNullOrEmpty(System.IO.Path.GetFileNameWithoutExtension(Name))) return null;

            return extension.ToLower().TrimStart(['.']);
         }
      }

      /// <summary>
      /// Gets or sets the views count of the file.
      /// </summary>
      /// <value>
      /// The views count in Int64.
      /// </value>
      public long Views { get; set; }

      /// <summary>
      /// Gets or sets the checksum of the file.
      /// </summary>
      /// <value>
      /// The checksum in String.
      /// </value>
      public string? Checksum { get; set; }

      /// <summary>
      /// Gets or sets the date the file was accessed last.
      /// </summary>
      /// <value>
      /// The last access date in DateTime.
      /// </value>
      public DateTime? DateAccessed { get; set; }

      /// <summary>
      /// Gets or sets the fingerprint of what the file looks like, see MediaFingerprint. It's null
      /// as long as none has been generated and MediaFingerprint.None when there's none to be had.
      /// </summary>
      public string? Fingerprint { get; set; }

      /// <summary>
      /// Gets or sets how sharp the file is, see MediaSharpness. It's null as long as it hasn't
      /// been measured and MediaSharpness.None when there's none to be had.
      /// </summary>
      public double? Sharpness { get; set; }

      /// <summary>
      /// Gets or sets the URL the file was downloaded from, if it was uploaded as one.
      /// </summary>
      public string? Url { get; set; }

      /// <summary>
      /// Gets or sets where the file was taken, which is none of a file that doesn't say.
      /// </summary>
      /// <value>
      /// The location of the latitude and the longitude the file was taken at.
      /// </value>
      public LocationType Location { get; set; } = new();

      /// <summary>
      /// Gets or sets whether the file says where it was taken. It's null as long as the file
      /// hasn't been read for it, for the ones that don't not to be read again on every scan.
      /// </summary>
      public bool? Located { get; set; }

      /// <summary>
      /// Gets or sets the city, the region and the country the location is named after, see
      /// MediaPlaces, of which any may be missing.
      /// </summary>
      public string? City { get; set; }
      public string? Region { get; set; }
      public string? Country { get; set; }

      /// <summary>
      /// Gets a tailored MediaContainer model describing a media file.
      /// </summary>
      public override Models.MediaContainer Model
      {
         get
         {
            var model = base.Model;

            model.Size = Size;
            model.Thumbnails = Thumbnails?.Count ?? 0;
            model.ContentType = ContentType;
            model.Extension = Extension;
            model.Views = Views;
            model.Checksum = Checksum;
            model.ThumbnailsId = ThumbnailsId;
            model.DateAccessed = DateAccessed;
            model.Fingerprint = Fingerprint;
            model.Sharpness = Sharpness;
            model.Url = Url;
            model.Location = Location.Valid ? Location.ToString() : null;
            model.Located = Located;
            model.City = City;
            model.Region = Region;
            model.Country = Country;

            return model;
         }

         set
         {
            if (value == null) return;

            base.Model = value;

            Size = value.Size ?? 0;
            Checksum = value.Checksum;
            ThumbnailsId = value.ThumbnailsId;
            Views = value.Views ?? 0;
            DateAccessed = value.DateAccessed;
            Fingerprint = value.Fingerprint;
            Sharpness = value.Sharpness;
            Url = value.Url;
            Location = new(value.Location);
            Located = value.Located;
            City = value.City;
            Region = value.Region;
            Country = value.Country;

            if (string.IsNullOrEmpty(Id)) throw new ArgumentNullException(nameof(Id), "The Id cannot be null or empty.");

            Thumbnails = new(ThumbnailsDatabase, ThumbnailsId ?? Id);
         }
      }

      #endregion // Fields

      #region Constructors

      public MediaFile(ILogger<MediaContainer> logger,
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

         if (string.IsNullOrEmpty(Id)) throw new InvalidOperationException("The Id cannot be null or empty.");

         if (string.IsNullOrEmpty(FullPath)) throw new InvalidOperationException("The FullPath cannot be null or empty.");

         Thumbnails = new(ThumbnailsDatabase, ThumbnailsId ?? Id);

         var fileSystemService = Services.GetRequiredService<IFileSystemService>();

         if (!Exists())
         {
            // Avoid updating or removing the file if it was located in a network mount that is currently unavailable
            // or if it's in the middle of being moved.
            if (fileSystemService.Mounts.Any(mount => FullPath != null && FullPath.StartsWith(mount.Folder) && !mount.Attached) || MediaLibrary.IsLocked(FullPath))
            {
               Skipped = true;
            }
            else
            {
               Deleted = true;

               // Delete the thumbnails belonging to the deleted file, unless another has them too.
               ReleaseThumbnails(ThumbnailsId ?? Id);
            }

            return;
         }

         try
         {
            // Acquire the common file information.
            FileInfo fileInfo = new(FullPath);

            Size = fileInfo.Length;
            DateCreated = fileInfo.CreationTimeUtc != DateTime.UnixEpoch ? fileInfo.CreationTimeUtc : null;
            DateModified = fileInfo.LastWriteTimeUtc != DateTime.UnixEpoch ? fileInfo.LastWriteTimeUtc : null;
         }
         catch (Exception e)
         {
            // Apparently something went wrong and most details of the file are  irretrievable. Most
            // likely the problem is that the combination of the file name and/or path are too long.
            // Better skip this file altogether.

            Logger.LogWarning("Failed To Retrieve File Information For: {}, Because: {}", FullPath, e.Message);

            Skipped = true;

            return;
         }

         if
         (
            (Created || Modified) &&
            (
               (Size != Original?.Size) ||
               (DateModified.TruncateToSeconds() != Original?.DateModified.TruncateToSeconds()) ||
               (DateCreated.TruncateToSeconds() != Original?.DateCreated.TruncateToSeconds())
            )
         )
         {
            try
            {
               Checksum = Size > 0 ? GetFileChecksum(FullPath) : null;
            }
            catch (Exception e)
            {
               Logger.LogWarning("Failed To Calculate File Checksum For: {}, Because: {}", FullPath, e.Message);
            }
         }

         // The thumbnails of a file are stored by what it holds, so those of a file that several
         // users have, or that's in several places, are generated and stored once. A file with
         // no checksum has them stored by its id, and so do the files indexed before any of this
         // until they're come by here.
         bool adopted = false;
         // Set only where this load itself creates the content-keyed row (the row didn't exist, so it
         // calls Initialize), never where it adopts or backfills a row another library may share. Only
         // such a freshly created row may be discarded if the bytes changed under it; a shared row must
         // not be, or one library's overwrite would drop another's thumbnails.
         bool generated = false;
         string? contentKey = null;

         try
         {
            contentKey = KeyOfThumbnails(Checksum, Size);
            string? key = contentKey;
            string wanted = key ?? Id;
            string current = ThumbnailsId ?? Id;

            if (wanted != current)
            {
               if ((Created || Modified) && (Checksum != Original?.Checksum))
               {
                  // What the file holds has changed, so its thumbnails are no longer those it had.
                  // Those of what it holds now may be there already from another that has it.
                  adopted = ThumbnailsDatabase.Exists(wanted);
               }
               else
               {
                  // The file is as it was and so are its thumbnails, which are copied to where
                  // they're shared from. Where they were is left as it is until the index has
                  // been told of the new place, see Saved().
                  ThumbnailsDatabase.Share(current, wanted);
               }

               if (ThumbnailsDatabase.Exists(current)) _released = current;

               ThumbnailsId = key;
               Thumbnails = new(ThumbnailsDatabase, wanted);
            }
         }
         catch (Exception e)
         {
            Logger.LogWarning("Failed To Share The Thumbnails Of: {}, Because: {}", FullPath, e.Message);
         }

         // Whether the file has been read for where it was taken along with its information, for
         // it not to be read again for it below.
         bool located = false;

         if ((Created || Modified) && (Checksum != Original?.Checksum))
         {
            try
            {
               GetFileInfo(FullPath, Size);

               located = true;
            }
            catch (Exception e)
            {
               Logger.LogWarning("Failed To Retrieve MediaFile Information For: {}, Because: {}", FullPath, e.Message);
            }

            bool hasEmbeddedSubtitles = false;

            try
            {
               // Cheap (ffprobe/ffmpeg, no whisper), so detected inline during scanning - the same
               // as thumbnails - rather than through the decoupled background transcription queue.
               hasEmbeddedSubtitles = DetectSubtitles(force: true);
            }
            catch (Exception e)
            {
               Logger.LogWarning("Failed To Detect Subtitles For: {}, Because: {}", FullPath, e.Message);
            }

            if (!hasEmbeddedSubtitles && !string.IsNullOrEmpty(Id))
            {
               // No embedded subtitles to fall back on - queue for whisper transcription, which is
               // CPU-heavy and runs on a separate, decoupled background worker so scanning itself
               // stays fast. See Services/TranscriptionService.cs.
               Services.GetRequiredService<ITranscriptionQueue>().Enqueue(MediaLibrary.Key(Id));
            }
         }
         else if (Settings.CurrentValue.Scanner.ForceDetectMissingSubtitles)
         {
            try
            {
               // Backfill embedded subtitle detection for already-indexed files that predate this
               // check (or were never re-scanned since), the same as ForceGenerateMissingThumbnails
               // does for thumbnails below. Unlike the checksum-changed path above, this doesn't
               // force a re-check of files already known to have (or not have) embedded subtitles.
               DetectSubtitles();
            }
            catch (Exception e)
            {
               Logger.LogWarning("Failed To Detect Subtitles For: {}, Because: {}", FullPath, e.Message);
            }
         }

         try
         {
            if (Thumbnails.Initialized)
            {
               if (adopted)
               {
                  // Another has the same file and its thumbnails are there already, so only
                  // those that are missing of them are generated.
                  GenerateThumbnails();
               }
               else if ((Created || Modified) && (Checksum != Original?.Checksum))
               {
                  // The row for the new key already exists although it wasn't adopted: another load of
                  // the same content created it in the meantime, so it may be shared. It isn't treated
                  // as this load's own, or discarding it on a mismatch below would drop another's row.
                  // Try to regenerate thumbnails for the file.
                  GenerateThumbnails(force: true);
               }
               else if (Settings.CurrentValue.Scanner.ForceGenerateMissingThumbnails)
               {
                  // Try to generate the missing thumbnails for the file.
                  GenerateThumbnails();
               }
            }
            else
            {
               // Initialize the record for the file so we wouldn't end up here next time.
               Thumbnails.Initialize();

               // The row did not exist until this load created it, so it is ours.
               generated = true;

               // Try to generate thumbnails for the file.
               GenerateThumbnails(force: true);
            }
         }
         catch (Exception e)
         {
            Logger.LogWarning("Failed To Generate Thumbnails For: {}, Because: {}", FullPath, e.Message);
         }

         // The thumbnails stored under a content-derived key must be of the very bytes the key was
         // computed from, because every library that holds that content adopts the row as it is. If
         // the file was overwritten while it was processed (a concurrent upload replacing it, or a
         // scan saving it), the key and the images read from later opens no longer agree. This is
         // checked by size and modification time, not by re-hashing every scanned file; on a mismatch
         // the freshly stored row is dropped so no unverified images stay under the key, and the file
         // is processed afresh on the next scan, when its changed size or time triggers a re-hash.
         if (contentKey is not null && generated)
         {
            try
            {
               var info = new FileInfo(FullPath);
               bool changed = !info.Exists || info.Length != Size ||
                              (DateModified is DateTime modified && info.LastWriteTimeUtc.TruncateToSeconds() != modified.TruncateToSeconds());

               if (changed && Thumbnails.Initialized)
               {
                  Thumbnails.DeleteAll();

                  Logger.LogWarning("Discarded The Thumbnails Of: {} Because It Changed While It Was Being Processed", FullPath);
               }
            }
            catch (Exception e)
            {
               Logger.LogWarning("Failed To Verify The Thumbnails Of: {}, Because: {}", FullPath, e.Message);
            }
         }

         // After the thumbnails, as those are what the fingerprint of a video is made of.
         try
         {
            if ((Created || Modified) && (Checksum != Original?.Checksum))
            {
               GenerateFingerprint(force: true);
            }
            else if (Settings.CurrentValue.Scanner.ForceGenerateMissingFingerprints)
            {
               // The files indexed before there were any fingerprints, the same as the backfills above.
               GenerateFingerprint();
            }
         }
         catch (Exception e)
         {
            Logger.LogWarning("Failed To Generate The Fingerprint For: {}, Because: {}", FullPath, e.Message);
         }

         // After the fingerprint, along with which that of a photo is measured when the photo is read.
         try
         {
            if ((Created || Modified) && (Checksum != Original?.Checksum))
            {
               GenerateSharpness(force: true);
            }
            else if (Settings.CurrentValue.Scanner.ForceGenerateMissingFingerprints)
            {
               // The files indexed before it was measured, along with the missing fingerprints as
               // it's what tells the one to keep of the files those find.
               GenerateSharpness();
            }
         }
         catch (Exception e)
         {
            Logger.LogWarning("Failed To Measure The Sharpness Of: {}, Because: {}", FullPath, e.Message);
         }

         // Where the file was taken, which it has been read for along with its information above
         // when that could be read, and is left to be named.
         try
         {
            if (located)
            {
               NameLocation();
            }
            else if (Settings.CurrentValue.Scanner.ForceReadMissingLocations)
            {
               // The files indexed before they were read for it, the same as the backfills above.
               Locate();
            }
         }
         catch (Exception e)
         {
            Logger.LogWarning("Failed To Locate: {}, Because: {}", FullPath, e.Message);
         }
      }

      #endregion // Constructors

      #region Common Functionality

      /// <summary>
      /// Retrieve the media file information and fill in the acquired details. This method is to be
      /// overridden for each individual type of media file with an implementation specific to that type.
      /// </summary>
      /// <param name="path">The full path to the physical file.</param>
      /// <param name="size">The size of the physical file.</param>
      public virtual void GetFileInfo(string path, long size)
      {
         throw new NotImplementedException("This MediaFile does not offer a GetFileInfo() method!");
      }


      /// <summary>
      /// Calculate the media file checksum. This method can be overridden for each individual type of
      // media file with an implementation specific to that type.
      /// </summary>
      /// <param name="path">The full path to the physical file.</param>
      public virtual string GetFileChecksum(string path)
      {
         Logger.LogDebug("Calculating Checksum For: {}", path);

         using var stream = File.OpenRead(path);

         return CalculateChecksum(stream);
      }

      /// <summary>
      /// Calculate the checksum of a stream of content, which is the 64-bit XXH3 hash of it with no
      /// seed as 16 lowercase hexadecimal digits. The UI calculates the very same of a file about to
      /// be uploaded to find out whether it's in the library already, so the two have to agree.
      /// </summary>
      /// <param name="content">The stream to read the content from.</param>
      public static string CalculateChecksum(Stream content)
      {
         int bytesRead;
         var hasher = new XxHash3();
         const int bufferSize = 1024 * 1024;
         byte[] buffer = new byte[bufferSize];
         using var stream = new BufferedStream(content, bufferSize);

         while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
         {
            hasher.Append(buffer.AsSpan(0, bytesRead));
         }

         return BitConverter.ToString(hasher.GetCurrentHash()).Replace("-", "").ToLower();
      }

      /// <summary>
      /// What the thumbnails of a file of a checksum and a size are stored by, or null of a file
      /// that has no checksum, the thumbnails of which are stored by its id.
      /// </summary>
      public static string? KeyOfThumbnails(string? checksum, long size)
      {
         return string.IsNullOrEmpty(checksum) ? null : checksum + "-" + size;
      }

      protected override void Saved()
      {
         base.Saved();

         var released = _released;

         _released = null;

         if (released is null) return;

         // Only once the index is known to have the thumbnails elsewhere, and they're there. The
         // file may have been given back what it had before it was saved, as it is when it's
         // changed by a client that has it as it was, and those it was to let go of are then
         // still its own.
         string held = Original?.ThumbnailsId ?? Id!;

         if (released == held || !ThumbnailsDatabase.Exists(held)) return;

         ReleaseThumbnails(released);
      }

      /// <summary>
      /// Deletes the thumbnails stored by a key unless a file of any library still has them,
      /// other than this one as the index has it. They're kept whenever that can't be told, and
      /// are then left for the cleanup to find.
      /// </summary>
      private void ReleaseThumbnails(string key)
      {
         try
         {
            // Those stored by the id of the file are its own.
            if (key != Id)
            {
               if (Services.GetService(typeof(IMediaLibraryProvider)) is not IMediaLibraryProvider libraries) return;

               // Some of the libraries can't be asked, and any of them may have these.
               if (!libraries.Complete) return;

               long holders = libraries.All.Sum(library => library.Index.Count("thumbnailsId", key));

               // This file itself, where the index has yet to be told that it no longer has them.
               if (Original?.ThumbnailsId == key) holders--;

               if (holders > 0) return;
            }

            ThumbnailsDatabase.DeleteThumbnails(key);
         }
         catch (Exception e)
         {
            Logger.LogWarning("Failed To Release The Thumbnails Of: {}, Because: {}", FullPath, e.Message);
         }
      }

      /// <summary>
      /// Generates the thumbnails for the current media file. This method is to be overridden for
      /// each individual type of media file with an implementation specific to that type.
      /// </summary>
      /// <param name="progress">The progress which is reflected in a ProgressBar and indicates how
      /// far the thumbnail generation for the current file has gone.</param>
      /// <param name="preview">The name of the recently generated thumbnail file in order to be
      /// previewed for the user.</param>
      /// <returns>The count of successfully generated thumbnails.</returns>
      public virtual int GenerateThumbnails(bool force = false)
      {
         throw new NotImplementedException("This MediaFile does not offer a GenerateThumbnails() method!");
      }

      /// <summary>
      /// Generates the transcript for the current media file's audio, if any. This method is to be
      /// overridden for each individual type of media file capable of being transcribed. The base
      /// implementation is a no-op since not every MediaFile type has audio to transcribe. Unlike
      /// DetectSubtitles() below, this uses whisper.cpp and is CPU-heavy, so it runs on a separate,
      /// decoupled background worker instead of inline during scanning - see
      /// Services/TranscriptionService.cs.
      /// </summary>
      /// <param name="force">Whether to regenerate the transcript even if one already exists.</param>
      public virtual void GenerateTranscript(bool force = false)
      {
      }

      /// <summary>
      /// Detects and uses the media file's own embedded subtitle streams, if any, in place of a
      /// whisper.cpp transcript. This method is to be overridden for each individual type of media
      /// file capable of carrying subtitles. The base implementation is a no-op since not every
      /// MediaFile type can. Unlike GenerateTranscript() above, this is cheap (an ffprobe/ffmpeg
      /// call, no whisper involved), so it runs inline during scanning, the same as thumbnails.
      /// </summary>
      /// <param name="force">Whether to re-probe even if the file was already checked before.</param>
      /// <returns>True if embedded subtitle streams were found and used, false otherwise.</returns>
      public virtual bool DetectSubtitles(bool force = false)
      {
         return false;
      }

      /// <summary>
      /// Finds out where the media file was taken and names the place, by which the files of a
      /// city or a country are found. The file is read for it the way it is for the rest of its
      /// information, see GetFileInfo, unless it has been already: one that was located without
      /// the places being there to name it by is named of the location kept of it.
      /// </summary>
      /// <returns>Whether the file says where it was taken.</returns>
      public bool Locate()
      {
         if (Located is null)
         {
            try
            {
               if (string.IsNullOrEmpty(FullPath)) throw new InvalidOperationException("The FullPath cannot be null or empty.");

               GetFileInfo(FullPath, Size);
            }
            catch (Exception e)
            {
               // Taken for a file that doesn't say, so it isn't tried again on every scan.
               Logger.LogDebug("Failed To Read The Location Of: {}, Because: {}", FullPath, e.Message);

               Location = new LocationType();
            }

            NameLocation();
         }
         else if ((Located == true) && (Country is null))
         {
            NameLocation();
         }

         return Located == true;
      }

      /// <summary>
      /// Names where the media file was taken after the place nearest to it, see MediaPlaces,
      /// which leaves it without a name when there are no places to go by, and keeps that the
      /// file has been read for it.
      /// </summary>
      protected void NameLocation()
      {
         Located = Location.Valid;

         City = Region = Country = null;

         if (!Location.Valid) return;

         var place = Services.GetService<IPlaceService>()?.Find(Location.Latitude!.Value, Location.Longitude!.Value);

         if (place == null) return;

         City = place.City;
         Region = place.Region;
         Country = place.Country;
      }

      /// <summary>
      /// Generates the fingerprint of what the media file looks like, by which the files that look
      /// alike are found whatever their size, compression or format. This method is to be overridden
      /// for each individual type of media file that has one.
      /// </summary>
      /// <param name="force">Whether to generate it again when the file has one already.</param>
      /// <returns>Whether the file has a fingerprint to go by.</returns>
      public virtual bool GenerateFingerprint(bool force = false)
      {
         return false;
      }

      /// <summary>
      /// Measures how sharp the media file is, by which the less blurred one of the files that look
      /// alike is told. This method is to be overridden for each individual type of media file
      /// that has it.
      /// </summary>
      /// <param name="force">Whether to measure it again when the file has it already.</param>
      /// <returns>Whether the file has a sharpness to go by.</returns>
      public virtual bool GenerateSharpness(bool force = false)
      {
         return false;
      }

      #endregion // Common Functionality

      #region Overrides

      /// <summary>
      /// Checks whether or not this media file has physical existence.
      /// </summary>
      /// <returns>
      ///   <c>true</c> if the file physically exists and <c>false</c> otherwise.
      /// </returns>
      public override bool Exists()
      {
         return File.Exists(FullPath);
      }

      /// <summary>
      /// Deletes the MediaFile from the disk and the MediaLibrary. Each MediaFile type can
      /// optionally override and implement its own delete method or its additional delete actions.
      /// </summary>
      /// <param name="permanent">if set to <c>true</c>, it permanently deletes the file from the disk
      /// and otherwise moves it to the recycle bin.</param>
      /// <remarks>
      /// There still exists a specific case which is not handled correctly. If the file to be deleted
      /// is in use by another process or program, Windows will prompt the user so and he can choose
      /// whether they want to try again or cancel the operation. The intention here was that it would
      /// simply queue the delete without notifying the user and attempt to delete the file cyclically
      /// until it succeeds. However, since the <seealso cref="FileSystem.DeleteFile"/> if used with
      /// the <seealso cref="RecycleOption"/> does not throw the <seealso cref="System.IO.IOException"/>,
      /// it currently will give up if the user chooses to cancel the delete.
      /// </remarks>
      public override void Delete(bool permanent = false)
      {
         if (!string.IsNullOrEmpty(FullPath))
         {
            if (Exists())
            {
               try
               {
                  if (permanent)
                  {
                     File.Delete(FullPath);
                  }
                  else
                  {
                     // send to recycle bin without UI dialogs
                     FileSystem.DeleteFile(FullPath, UIOption.OnlyErrorDialogs,
                                           RecycleOption.SendToRecycleBin);
                  }

                  Deleted = true;

                  if (!string.IsNullOrEmpty(Id)) ReleaseThumbnails(ThumbnailsId ?? Id);

                  return;
               }
               catch (Exception e)
               {
                  Logger.LogWarning("Failed To Delete: {}, Because: {}", FullPath, e.Message);
               }
            }
         }
      }

      /// <summary>
      /// Moves (or Renames) the MediaFile from one location or name to another.
      /// </summary>
      /// <param name="destination">The full path of the new name and location.</param>
      public override void Move(string destination)
      {
         if (string.IsNullOrEmpty(FullPath)) throw new ArgumentNullException(nameof(FullPath), "The FullPath cannot be null or empty.");

         var source = FullPath;

         if (destination == source) return;

         // Split the path in parent, child components.
         var pathComponents = GetPathComponents(destination);

         // Keep anything else, e.g. the scanner, off both locations until the index has caught up.
         using var _ = MediaLibrary.LockPaths(source, destination);

         var previousName = Name;
         var previousParent = Parent;
         var previousParentType = ParentType;

         if (pathComponents.Parent != null)
         {
            Directory.CreateDirectory(pathComponents.Parent);
         }

         File.Move(source, destination);

         try
         {
            // Update the MediaFile's Name.
            Name = pathComponents.Child;

            // Now that the MediaFile has successfully been moved, update its Parent if needed.
            if (pathComponents.Parent != null)
            {
               // Determine whether the Parent needs to be updated.
               if (pathComponents.Parent != Path)
               {
                  // Yes, we need to update the Parent, let's infer the new Parent's type.
                  Type? parentType = GetMediaContainerType(GetPathComponents(pathComponents.Parent).Child);

                  if (parentType is not null)
                  {
                     // Now let's instantiate the new Parent.
                     Parent = Activator.CreateInstance(parentType, Logger, Services, Settings, ThumbnailsDatabase, MediaLibrary, null, pathComponents.Parent, Progress) as MediaContainer;
                     ParentType = Parent?.Type;
                  }
               }
            }
            else
            {
               if (MediaLibrary.Path != Path)
               {
                  // The path supplied refers to the root of the MediaLibrary i.e. the "/". We simply set
                  // the parent to the MediaLibrary instance itself.

                  Parent = MediaLibrary;
                  ParentType = Parent.Type;
               }
            }

            // Update the index straight away while the paths are still locked.
            if (!Save())
            {
               throw new InvalidOperationException("Failed to update the file in the index.");
            }
         }
         catch
         {
            Name = previousName;
            Parent = previousParent;
            ParentType = previousParentType;

            // Put the file back where it was so the disk and the index remain consistent.
            try
            {
               File.Move(destination, source);
            }
            catch (Exception e)
            {
               Logger.LogError("Failed To Restore File: {} -> {}, Because: {}", destination, source, e.Message);
            }

            throw;
         }

         // Forget the id generated for the old path so a new file created there won't reuse it.
         MediaLibrary.ClearCache(source);
      }

      #endregion // Overrides
   }
}