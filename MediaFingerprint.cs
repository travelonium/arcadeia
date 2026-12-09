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

using System.Numerics;
using ImageMagick;

namespace Arcadeia
{
   /// <summary>
   /// The fingerprint of what a photo or a video looks like, as opposed to the checksum of its
   /// bytes. It's a 64-bit difference hash: the photo is turned upright, flattened to shades of gray
   /// and shrunk to 9 by 8 pixels, and each bit tells whether a pixel is brighter than the one to its
   /// right. The copies of a photo of another size, compression or format have the same or nearly
   /// the same fingerprint, while a cropped, rotated or edited one doesn't. The fingerprint of a
   /// video is made the same way of a row of each of 8 frames through its length. That of a photo
   /// is made of its thumbnail of the whole photo when it has one, which comes out the same or a bit
   /// apart from that of the photo itself.
   /// </summary>
   public static class MediaFingerprint
   {
      /// <summary>
      /// The fingerprint of the photos there's nothing to tell apart by, e.g. a blank one, which
      /// would otherwise all look alike. It also stands for the files that couldn't be read, so they
      /// aren't tried again on every scan.
      /// </summary>
      public const string None = "none";

      /// <summary>
      /// The number of bits two fingerprints may differ in and still be taken for the same photo.
      /// </summary>
      public const int Tolerance = 3;

      /// <summary>
      /// The number of bits the fingerprints of two videos of the same length may differ in and
      /// still be taken for the same video. It's more than of the photos as the frames of a copy
      /// aren't taken at exactly the same moments, and the length is there to tell them apart by.
      /// </summary>
      public const int VideoTolerance = 6;

      /// <summary>
      /// The fewest bits of a fingerprint that have to be set, and to be clear, for it to tell a
      /// photo from the others.
      /// </summary>
      public const int MinimumBits = 8;

      /// <summary>
      /// The fewest rows of the fingerprint of a photo that have to differ from each other. It
      /// isn't asked of a video, whose rows are the same when its picture stays the same.
      /// </summary>
      public const int MinimumRows = 3;

      private const int Columns = 9;
      private const int Rows = 8;

      /// <summary>
      /// Calculate the fingerprint of a photo file.
      /// </summary>
      /// <param name="path">The full path to the physical file.</param>
      /// <returns>The fingerprint as 16 lowercase hexadecimal digits, or None.</returns>
      public static string Calculate(string path)
      {
         // Only the first frame of an animation or a photo with several pages.
         using var image = new MagickImage(path);

         return Calculate(image);
      }

      /// <summary>
      /// Calculate the fingerprint of an image, which is changed in the process.
      /// </summary>
      public static string Calculate(MagickImage image)
      {
         return Hash(Shrink(image, Rows), MinimumRows);
      }

      /// <summary>
      /// Calculate the fingerprint of a video from the frames taken of it at even steps through its
      /// length, which are its thumbnails. Each of the 8 rows of the fingerprint is a frame shrunk
      /// to a single row, so it tells how the picture changes through the video. The frames are
      /// chosen at even steps when there are more than 8, and each one makes several rows when
      /// there are fewer, down to the fingerprint of a photo for a single frame.
      /// </summary>
      /// <param name="frames">The frames in the order they're of in the video, as image files.</param>
      /// <returns>The fingerprint, None, or null when there are no frames to go by.</returns>
      public static string? Calculate(IReadOnlyList<byte[]> frames)
      {
         if (frames.Count == 0) return null;

         var values = new List<byte>(Columns * Rows);

         if (frames.Count >= Rows)
         {
            for (int row = 0; row < Rows; row++)
            {
               using var image = new MagickImage(frames[(int)((row + 0.5) * frames.Count / Rows)]);

               values.AddRange(Shrink(image, 1));
            }
         }
         else
         {
            for (int index = 0; index < frames.Count; index++)
            {
               using var image = new MagickImage(frames[index]);

               values.AddRange(Shrink(image, ((index + 1) * Rows / frames.Count) - (index * Rows / frames.Count)));
            }
         }

         return Hash([.. values]);
      }

      /// <summary>
      /// Shrink an image to the given number of rows of gray pixels, changing it in the process.
      /// </summary>
      private static byte[] Shrink(MagickImage image, int rows)
      {
         image.AutoOrient();

         // What's behind the transparent parts would otherwise be whatever the format left there.
         image.BackgroundColor = MagickColors.White;
         image.Alpha(AlphaOption.Remove);

         image.ColorSpace = ColorSpace.Gray;
         image.FilterType = FilterType.Triangle;
         image.Resize(new MagickGeometry(Columns, (uint)rows) { IgnoreAspectRatio = true });

         using var pixels = image.GetPixelsUnsafe();

         return pixels.ToByteArray(0, 0, Columns, (uint)rows, "I") ?? [];
      }

      /// <summary>
      /// The fingerprint of 8 rows of 9 gray pixels, or None when they have nothing to tell by.
      /// </summary>
      /// <param name="rows">The fewest rows that have to differ from each other in their bits.</param>
      internal static string Hash(byte[] values, int rows = 1)
      {
         if (values.Length < Columns * Rows) return None;

         // Nothing to go by when the brightest and the darkest of it are about the same.
         if (values.Max() - values.Min() < 8) return None;

         ulong hash = 0;

         for (int row = 0; row < Rows; row++)
         {
            for (int column = 0; column < Columns - 1; column++)
            {
               hash <<= 1;

               if (values[row * Columns + column] > values[row * Columns + column + 1]) hash |= 1;
            }
         }

         // A page of text, a drawing on a blank sheet and the like come down to a few bits at most,
         // which different ones of them would have in common, so there's nothing to tell those by.
         int bits = BitOperations.PopCount(hash);

         if ((bits < MinimumBits) || (bits > 64 - MinimumBits)) return None;

         // A page of text from margin to margin is the same from top to bottom, and so is any other
         // one of its layout.
         if (Enumerable.Range(0, Rows).Select(row => (byte)(hash >> (row * 8))).Distinct().Count() < rows) return None;

         return hash.ToString("x16");
      }

      /// <summary>
      /// The number of bits two fingerprints differ in, or null when either isn't one.
      /// </summary>
      public static int? Distance(string? left, string? right)
      {
         if (!TryParse(left, out ulong a) || !TryParse(right, out ulong b)) return null;

         return BitOperations.PopCount(a ^ b);
      }

      private static bool TryParse(string? fingerprint, out ulong value)
      {
         value = 0;

         return (fingerprint?.Length == 16) && ulong.TryParse(fingerprint, System.Globalization.NumberStyles.HexNumber, null, out value);
      }
   }
}
