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

namespace Arcadeia
{
   /// <summary>
   /// How sharp a photo is, by which the less blurred one of the photos that look alike is told.
   /// It's the variance of the edges of the photo, which is how much each of its pixels differs
   /// from the ones around it, in shades of gray and of the photo itself, shrunk when it's larger
   /// than it takes to tell. A blurred photo has softer edges and so a
   /// lower sharpness than a crisp one of the same picture. It says nothing of two different
   /// pictures, as one of a wall is less sharp than one of a tree however well it's taken.
   /// </summary>
   public static class MediaSharpness
   {
      /// <summary>
      /// The sharpness of the photos there's none to be had of, e.g. the ones that couldn't be
      /// read, so they aren't tried again on every scan.
      /// </summary>
      public const double None = 0.0;

      /// <summary>
      /// The most pixels of the longer side a photo is measured at. A larger photo is shrunk to it,
      /// which leaves the grain and the compression of the photo out of it while a blur of a pixel
      /// or two still tells. The photos compared are those of the same pixels, so they're all
      /// measured at the same size.
      /// </summary>
      public const int Size = 2048;

      /// <summary>
      /// How many times smaller than it is a photo is measured at the least, as the blocks a photo
      /// is compressed in would otherwise count for edges and make a copy that's compressed more
      /// come out the sharper one.
      /// </summary>
      public const int Shrink = 2;

      /// <summary>
      /// Calculate the sharpness of a photo as an image file.
      /// </summary>
      /// <returns>The sharpness, or None when the image is too small to tell.</returns>
      public static double Calculate(byte[] data)
      {
         using var image = new MagickImage(data);

         return Calculate(image);
      }

      /// <summary>
      /// Calculate the sharpness of an image, which is changed in the process.
      /// </summary>
      public static double Calculate(MagickImage image)
      {
         image.AutoOrient();

         // What's behind the transparent parts would otherwise be whatever the format left there.
         image.BackgroundColor = MagickColors.White;
         image.Alpha(AlphaOption.Remove);

         image.ColorSpace = ColorSpace.Gray;

         // Fit within, the longer side whichever way the photo is turned.
         uint size = Math.Min(Size, Math.Max(image.Width, image.Height) / Shrink);

         if (size >= 3) image.Resize(new MagickGeometry(size, size));

         int width = (int)image.Width;
         int height = (int)image.Height;

         using var pixels = image.GetPixelsUnsafe();

         return Calculate(pixels.ToByteArray(0, 0, (uint)width, (uint)height, "I") ?? [], width, height);
      }

      /// <summary>
      /// The sharpness of rows of gray pixels, which is the variance of how much each of them
      /// differs from the four next to it.
      /// </summary>
      internal static double Calculate(byte[] values, int width, int height)
      {
         if ((width < 3) || (height < 3) || (values.Length < width * height)) return None;

         double sum = 0.0, squares = 0.0;

         for (int row = 1; row < height - 1; row++)
         {
            for (int column = 1; column < width - 1; column++)
            {
               int index = row * width + column;
               int edge = values[index - width] + values[index - 1] + values[index + 1] + values[index + width] - (4 * values[index]);

               sum += edge;
               squares += edge * edge;
            }
         }

         long count = (long)(width - 2) * (height - 2);
         double mean = sum / count;

         return Math.Round((squares / count) - (mean * mean), 2);
      }
   }
}
