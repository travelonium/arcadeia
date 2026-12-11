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
using Microsoft.Extensions.Options;
using ImageMagick;
using Arcadeia.Configuration;

namespace Arcadeia
{
   class PhotoFile : MediaFile
   {
      #region Constants

      #endregion // Constants

      #region Fields

      /// <summary>
      /// Gets or sets the date the photo was originally taken.
      /// </summary>
      /// <value>
      /// The original date in DateTime.
      /// </value>
      public DateTime? DateTaken { get; set; }

      private long? _width;
      private long? _height;

      /// <summary>
      /// Gets or sets the resolution of the photo file.
      /// </summary>
      /// <value>
      /// The photo file resolution.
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
      /// Gets a tailored MediaContainer model describing a photo file.
      /// </summary>
      public override Models.MediaContainer Model
      {
         get
         {
            var model = base.Model;

            model.DateTaken = DateTaken;
            model.Width = Resolution.Width;
            model.Height = Resolution.Height;

            return model;
         }

         set
         {
            if (value == null) return;

            base.Model = value;

            if (value.DateTaken.HasValue)
            {
               DateTaken = value.DateTaken.Value;
            }

            Resolution = new(value.Width, value.Height);
         }
      }

      #endregion // Fields

      #region Constructors

      public PhotoFile(ILogger<MediaContainer> logger,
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

      #region Photo File Operations

      public MagickImageInfo? GetImageInfo(string path)
      {
         try
         {
            return new MagickImageInfo(path);
         }
         catch (Exception e)
         {
            Logger.LogDebug("Failed To Retrieve Information For: {}, Because: {}", path, e.Message);
         }

         return null;
      }

      public IExifProfile? GetImageExifProfile(string path)
      {
         try
         {
            using var image = new MagickImage(path);
            return image.GetExifProfile();
         }
         catch (Exception e)
         {
            Logger.LogDebug("Failed To Retrieve Exif Profile For: {}, Because: {}", path, e.Message);
         }

         return null;
      }

      public override void GetFileInfo(string path, long size)
      {
         if (size == 0)
         {
            DateTaken = null;
            Resolution = new ResolutionType();
            Location = new LocationType();

            return;
         }

         var info = GetImageInfo(path);

         /*--------------------------------------------------------------------------------
                                             RESOLUTION
         --------------------------------------------------------------------------------*/

         if (info != null)
         {
            Resolution = new ResolutionType(info.Width, info.Height);
         }

         /*--------------------------------------------------------------------------------
                                            EXIF PROFILE
         --------------------------------------------------------------------------------*/

         var profile = GetImageExifProfile(path);

         if (profile != null)
         {
            IExifValue? value = profile.Values.FirstOrDefault(val => val.Tag == ExifTag.DateTimeOriginal) ??
                                profile.Values.FirstOrDefault(val => val.Tag == ExifTag.DateTimeDigitized);

            if (value != null)
            {
               if (DateTime.TryParseExact(value.ToString(), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
               {
                  DateTaken = date != DateTime.UnixEpoch ? date : null;
               }
            }
         }

         /*--------------------------------------------------------------------------------
                                              LOCATION
         --------------------------------------------------------------------------------*/

         // Where the photo was taken, of the profile it's read for anyway
         Location = MediaMetadata.PhotoLocation(profile);
      }

      /// <summary>
      /// Whether the sharpness of the photo has been measured along with its fingerprint, for the
      /// photo not to be read again for it.
      /// </summary>
      private bool _measured = false;

      /// <summary>
      /// Overrides the GenerateFingerprint() method of the MediaFile generating the fingerprint of
      /// the photo file from the photo itself, not from its thumbnails which may be cropped. The
      /// sharpness of the photo is measured along with it when it's to be, as the photo is read
      /// for either.
      /// </summary>
      public override bool GenerateFingerprint(bool force = false)
      {
         // Null as long as it hasn't been tried, so the files there's none to be had of aren't read
         // again on every scan.
         if (!force && Fingerprint is not null) return Fingerprint != MediaFingerprint.None;

         if ((Size == 0) || string.IsNullOrEmpty(FullPath))
         {
            Fingerprint = MediaFingerprint.None;

            return false;
         }

         try
         {
            // Only the first frame of an animation or a photo with several pages.
            using var image = new MagickImage(FullPath);

            if (force || Sharpness is null)
            {
               try
               {
                  using var copy = (MagickImage)image.Clone();

                  Sharpness = MediaSharpness.Calculate(copy);
               }
               catch (Exception e)
               {
                  Logger.LogDebug("Sharpness Generation Failed For: {}, Because: {}", FullPath, e.Message);

                  Sharpness = MediaSharpness.None;
               }

               _measured = true;
            }

            Fingerprint = MediaFingerprint.Calculate(image);
         }
         catch (Exception e)
         {
            Logger.LogDebug("Fingerprint Generation Failed For: {}, Because: {}", FullPath, e.Message);

            Fingerprint = MediaFingerprint.None;
         }

         return Fingerprint != MediaFingerprint.None;
      }

      /// <summary>
      /// Overrides the GenerateSharpness() method of the MediaFile measuring how sharp the photo
      /// is from the photo itself, as its thumbnails are too small to tell a photo that's only a
      /// little blurred by.
      /// </summary>
      public override bool GenerateSharpness(bool force = false)
      {
         // Null as long as it hasn't been tried, the same as the fingerprint, and measured along
         // with that when the photo was read for it.
         if (_measured || (!force && Sharpness is not null)) return Sharpness > MediaSharpness.None;

         if ((Size == 0) || string.IsNullOrEmpty(FullPath))
         {
            Sharpness = MediaSharpness.None;

            return false;
         }

         try
         {
            using var image = new MagickImage(FullPath);

            Sharpness = MediaSharpness.Calculate(image);
         }
         catch (Exception e)
         {
            Logger.LogDebug("Sharpness Generation Failed For: {}, Because: {}", FullPath, e.Message);

            Sharpness = MediaSharpness.None;
         }

         return Sharpness > MediaSharpness.None;
      }

      public byte[]? Preview(int width = 0, int height = 0, MagickFormat format = MagickFormat.Jpeg)
      {
         byte[]? output = null;

         if (FullPath is null) return null;

         using (var image = new MagickImage(FullPath))
         {
            try
            {
               // Convert the photo's format in case the encoder is missing as it is in case of HEIC files
               image.Format = format;

               image.AutoOrient();

               if ((width > 0) || (height > 0))
               {
                  var size = new MagickGeometry((uint)width, (uint)height)
                  {
                     IgnoreAspectRatio = false,
                     Greater = true,
                     Less = false,
                  };

                  image.Resize(size);
               }

               output = image.ToByteArray();
            }
            catch (Exception e)
            {
               Logger.LogWarning("Failed To Resize: {}, Because: {}", FullPath, e.Message);
               Logger.LogDebug("{}", e.ToString());
            }
         }

         return output;
      }

      private byte[]? GenerateThumbnail(string path, int width, int height, bool crop)
      {
         byte[]? output = null;

         using (var image = new MagickImage(path))
         {
            try
            {
               var size = new MagickGeometry((width > 0) ? (uint)(width) : image.BaseWidth, (height > 0) ? (uint)(height) : image.BaseHeight)
               {
                  IgnoreAspectRatio = false,
                  FillArea = crop
               };

               // Convert the photo's format in case the encoder is missing as it is in case of HEIC files
               image.Format = MagickFormat.Jpeg;

               image.AutoOrient();
               image.Thumbnail(size);

               if (crop)
               {
                  image.Extent(size, Gravity.Center);
               }

               output = image.ToByteArray();
            }
            catch (Exception e)
            {
               Logger.LogDebug("Thumbnail Generation Failed For: {}, Because: {}", path, e.Message);
            }
         }

         return output;
      }

      /// <summary>
      /// Overrides the GenerateThumbnails() method of the MediaFile generating thumbnails for the
      /// photo file.
      /// </summary>
      /// <returns>The count of successfully generated thumbnails.</returns>
      /// <summary>
      /// Counts the thumbnails generated for the supplied thumbnail settings, which must match the
      /// iterations of the generation loop for the reported progress not to exceed 1.
      /// </summary>
      internal static int CountThumbnails(IEnumerable<ThumbnailSettings> thumbnails)
      {
         return thumbnails.Sum(item => Math.Max(1, item.Count));
      }

      public override int GenerateThumbnails(bool force = false)
      {
         int thumbnails = 0, total = 0, generated = 0;
         string[] nullColumns = Thumbnails?.NullColumns ?? [];

         // Make sure the photo file is valid and not corrupted or empty.
         if ((Size == 0) || (Resolution.Height == 0) || (Resolution.Width == 0))
         {
            return thumbnails;
         }

         /*----------------------------------------------------------------------------------
                                         GENERATE THUMBNAILS
         ----------------------------------------------------------------------------------*/

         // Calculate the total number of thumbnails to be generated used for progress reporting
         total = CountThumbnails(Settings.CurrentValue.Thumbnails.Photo.Values);

         Progress?.Report(0.0f);

         foreach (var item in Settings.CurrentValue.Thumbnails.Photo)
         {
            string label = item.Key;
            bool crop = item.Value.Crop;
            int count = item.Value.Count;
            int width = item.Value.Width;
            int height = item.Value.Height;

            for (int counter = 0; counter < Math.Max(1, count); counter++)
            {
               byte[]? thumbnail = null;
               string column = (count >= 1) ? string.Format("{0}{1}", item.Key, counter) : label;

               if (!force)
               {
                  // Skip the thumbnail generation for this specific thumbnail if it already exists.
                  if (!nullColumns.Contains(column, StringComparer.InvariantCultureIgnoreCase)) continue;
               }

               Logger.LogTrace("Generating The {} Thumbnail For: {}", column, FullPath);

               // Generate the thumbnail.
               if (!string.IsNullOrEmpty(FullPath)) thumbnail = GenerateThumbnail(FullPath, width, height, crop);

               // Report the progress
               Progress?.Report((float)++generated / (float)total);

               if ((thumbnail != null) && (thumbnail.Length > 0))
               {
                  // Add the newly generated thumbnail to the database.
                  if (count >= 1)
                  {
                     if (Thumbnails is not null) Thumbnails[counter] = thumbnail;
                  }
                  else
                  {
                     if (Thumbnails is not null) Thumbnails[label] = thumbnail;
                  }

                  thumbnails++;
               }
            }
         }

         Progress?.Report(1.0f);

         return thumbnails;
      }

      #endregion // Photo File Operations
   }
}