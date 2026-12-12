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

using ImageMagick;

namespace Arcadeia.Users
{
   /// <summary>
   /// The picture of a user, which is made of an image they upload: a square of it, of one size
   /// and one format whatever was uploaded, with nothing left in it of what the image told of
   /// where and what it was taken with.
   /// </summary>
   public static class ProfilePicture
   {
      /// <summary>The width and the height of a picture in pixels.</summary>
      public const uint Size = 256;

      /// <summary>How large an uploaded image may be in bytes.</summary>
      public const long MaximumLength = 8 * 1024 * 1024;

      /// <summary>How wide or tall an uploaded image may be in pixels, as it's all held in memory.</summary>
      public const uint MaximumDimension = 12000;

      public const string ContentType = "image/jpeg";

      public const string Rule = "A picture is a JPEG, PNG, WebP or GIF image of up to 8 MB.";

      /// <summary>
      /// Makes the picture of an uploaded image, or nothing when it isn't one of the kinds that
      /// are taken. The kind is told by what the image holds and never by its name, and none
      /// other is given to be read, as some of what can be read does more than hold a picture.
      /// </summary>
      public static byte[]? Make(byte[] data)
      {
         if (data.Length == 0 || data.Length > MaximumLength) return null;

         try
         {
            var info = new MagickImageInfo(data);

            if (info.Format is not (MagickFormat.Jpeg or MagickFormat.Jpg or MagickFormat.Png or MagickFormat.WebP or MagickFormat.Gif)) return null;

            if (info.Width == 0 || info.Height == 0 || info.Width > MaximumDimension || info.Height > MaximumDimension) return null;

            // The first frame alone of one that moves
            using var image = new MagickImage(data, new MagickReadSettings { Format = info.Format, FrameIndex = 0, FrameCount = 1 });

            image.AutoOrient();

            // What shows through is white, as the format it's stored in has nothing see-through
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaOption.Remove);

            var size = new MagickGeometry(Size, Size) { FillArea = true };

            image.Thumbnail(size);
            image.Extent(size, Gravity.Center);
            image.Strip();

            image.Format = MagickFormat.Jpeg;
            image.Quality = 85;

            return image.ToByteArray();
         }
         catch (MagickException)
         {
            return null;
         }
      }
   }
}
