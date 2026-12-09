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
using Xunit;

namespace Arcadeia.Tests
{
    /// <summary>
    /// Tests how sharp a photo is told to be on images made up for the purpose. A blurred copy of
    /// an image has to come out clearly less sharp than the image, and a copy that's only compressed
    /// more no sharper.
    /// </summary>
    // The images made up for the tests come of a seed that is set for all of ImageMagick at once,
    // so the classes making them up aren't run at the same time.
    [Collection("ImageMagick Random Seed")]
    public class MediaSharpnessTests
    {
        private static MagickImage Scene(int seed, uint width = 1920, uint height = 1440)
        {
            MagickNET.SetRandomSeed((ulong)seed);

            return new MagickImage("plasma:fractal", new MagickReadSettings { Width = width, Height = height }) { Format = MagickFormat.Png };
        }

        // The sharpness of an image after it has been changed, written as a photo and read again.
        private static double Sharpness(MagickImage source, Action<MagickImage>? change = null, uint quality = 90)
        {
            using var copy = (MagickImage)source.Clone();

            change?.Invoke(copy);
            copy.Format = MagickFormat.Jpeg;
            copy.Quality = quality;

            return MediaSharpness.Calculate(copy.ToByteArray());
        }

        public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 8).Select(seed => new object[] { seed });

        [Theory]
        [MemberData(nameof(Seeds))]
        public void Calculate_OfABlurredCopy_IsClearlyLessThanOfTheImage(int seed)
        {
            using var scene = Scene(seed);

            double sharp = Sharpness(scene);
            double blurred = Sharpness(scene, image => image.Blur(0, 4));
            double shaken = Sharpness(scene, image => image.MotionBlur(0, 8, 30));

            Assert.True(sharp > MediaSharpness.None);
            Assert.True(blurred < sharp * 0.8, $"{blurred} of the blurred one against {sharp}");
            Assert.True(shaken < sharp * 0.8, $"{shaken} of the shaken one against {sharp}");
        }

        [Theory]
        [MemberData(nameof(Seeds))]
        public void Calculate_OfAMoreBlurredCopy_IsLess(int seed)
        {
            using var scene = Scene(seed);

            double[] values = [.. new double[] { 0, 2, 4, 8 }.Select(sigma => Sharpness(scene, image => { if (sigma > 0) image.Blur(0, sigma); }))];

            Assert.Equal(values.OrderByDescending(value => value), values);
        }

        [Theory]
        [MemberData(nameof(Seeds))]
        public void Calculate_OfACopyCompressedMore_IsNotClearlyMore(int seed)
        {
            using var scene = Scene(seed);

            double fine = Sharpness(scene, quality: 95);

            // It may well be less, which is no harm as it's the smaller file as well, but the blocks
            // it's compressed in aren't to make it the one that's kept for being the sharper.
            foreach (uint quality in new uint[] { 85, 70, 50, 30 })
            {
                Assert.True(Sharpness(scene, quality: quality) <= fine * 1.15, $"at a quality of {quality} against {fine}");
            }
        }

        [Fact]
        public void Calculate_OfAnImageOnItsSide_IsTheSame()
        {
            using var scene = Scene(1, 3200, 2400);
            using var turned = (MagickImage)scene.Clone();

            turned.Rotate(90);

            double expected = MediaSharpness.Calculate(scene);

            Assert.InRange(MediaSharpness.Calculate(turned), expected * 0.98, expected * 1.02);
        }

        [Fact]
        public void Calculate_OfPixels_IsTheVarianceOfTheirEdges()
        {
            // The two pixels that have all four of the ones next to them differ from those by -40
            // and by 10, which is 15 either way of what they do on the average.
            byte[] values =
            [
                10, 10, 10, 10,
                10, 20, 10, 10,
                10, 10, 10, 10,
            ];

            Assert.Equal(625.0, MediaSharpness.Calculate(values, 4, 3));
        }

        [Fact]
        public void Calculate_OfAnEvenImage_IsNone()
        {
            using var image = new MagickImage(MagickColors.Gray, 640, 480);

            Assert.Equal(MediaSharpness.None, MediaSharpness.Calculate(image));
        }

        [Fact]
        public void Calculate_OfTooFewPixels_IsNone()
        {
            Assert.Equal(MediaSharpness.None, MediaSharpness.Calculate([1, 2, 3, 4], 2, 2));
            Assert.Equal(MediaSharpness.None, MediaSharpness.Calculate([1, 2, 3], 3, 3));
        }
    }
}
