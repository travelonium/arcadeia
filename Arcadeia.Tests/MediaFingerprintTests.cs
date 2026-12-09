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
    /// Tests the fingerprint of what a photo looks like on images made up for the purpose, which
    /// are smoother than most photos. The copies of an image have to stay within the tolerance of
    /// it and different images well beyond.
    /// </summary>
    // The images made up for the tests come of a seed that is set for all of ImageMagick at once,
    // so the classes making them up aren't run at the same time.
    [Collection("ImageMagick Random Seed")]
    public class MediaFingerprintTests
    {
        private static MagickImage Scene(int seed, uint width = 800, uint height = 600)
        {
            MagickNET.SetRandomSeed((ulong)seed);

            return new MagickImage("plasma:fractal", new MagickReadSettings { Width = width, Height = height }) { Format = MagickFormat.Png };
        }

        private static string Fingerprint(MagickImage image)
        {
            using var copy = (MagickImage)image.Clone();

            return MediaFingerprint.Calculate(copy);
        }

        // The fingerprint of an image after it has been changed, written in a format and read again.
        private static string Copy(MagickImage source, Action<MagickImage> change, MagickFormat format = MagickFormat.Jpeg, uint quality = 85)
        {
            using var copy = (MagickImage)source.Clone();

            change(copy);
            copy.Format = format;
            copy.Quality = quality;

            using var read = new MagickImage(copy.ToByteArray());

            return MediaFingerprint.Calculate(read);
        }

        public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 12).Select(seed => new object[] { seed });

        [Theory]
        [MemberData(nameof(Seeds))]
        public void Calculate_OfTheCopiesOfAnImage_StaysWithinTheTolerance(int seed)
        {
            using var scene = Scene(seed);
            string original = Fingerprint(scene);

            var copies = new Dictionary<string, string>
            {
                ["compressed"] = Copy(scene, _ => { }),
                ["compressed a lot"] = Copy(scene, _ => { }, quality: 40),
                ["half the size"] = Copy(scene, image => image.Resize(400, 300)),
                ["a thumbnail"] = Copy(scene, image => image.Resize(160, 120), quality: 60),
                ["webp"] = Copy(scene, image => image.Resize(512, 384), MagickFormat.WebP, 70),
                ["gif"] = Copy(scene, image => image.Resize(320, 240), MagickFormat.Gif),
                ["brighter"] = Copy(scene, image => image.BrightnessContrast(new Percentage(10), new Percentage(0))),
            };

            Assert.Equal(16, original.Length);

            foreach (var copy in copies)
            {
                int? distance = MediaFingerprint.Distance(original, copy.Value);

                Assert.True(distance <= MediaFingerprint.Tolerance, $"{copy.Key}: {distance} bits apart");
            }
        }

        [Fact]
        public void Calculate_OfDifferentImages_IsWellBeyondTheTolerance()
        {
            var fingerprints = Enumerable.Range(1, 12).Select(seed => { using var scene = Scene(seed); return Fingerprint(scene); }).ToList();

            for (int i = 0; i < fingerprints.Count; i++)
            {
                for (int j = i + 1; j < fingerprints.Count; j++)
                {
                    Assert.True(MediaFingerprint.Distance(fingerprints[i], fingerprints[j]) > 2 * MediaFingerprint.Tolerance);
                }
            }
        }

        [Fact]
        public void Calculate_OfATurnedImage_IsAnotherOne()
        {
            using var scene = Scene(1);

            Assert.True(MediaFingerprint.Distance(Fingerprint(scene), Copy(scene, image => image.Rotate(90))) > 2 * MediaFingerprint.Tolerance);
        }

        [Fact]
        public void Calculate_OfAnImageTurnedByItsOrientationOnly_IsTheSame()
        {
            using var scene = Scene(2);
            using var turned = (MagickImage)scene.Clone();

            // Stored on its side and marked to be shown upright, the way cameras do.
            turned.Rotate(90);
            turned.Orientation = OrientationType.LeftBottom;

            Assert.True(MediaFingerprint.Distance(Fingerprint(scene), Fingerprint(turned)) <= MediaFingerprint.Tolerance);
        }

        [Fact]
        public void Calculate_OfAnImageWithNothingToTellItBy_IsNone()
        {
            using var blank = new MagickImage(MagickColors.White, 640, 480);
            using var dark = new MagickImage(new MagickColor("#101010"), 640, 480);

            Assert.Equal(MediaFingerprint.None, MediaFingerprint.Calculate(blank));
            Assert.Equal(MediaFingerprint.None, MediaFingerprint.Calculate(dark));
        }

        // The lines of a page of text are drawn as bars of the lengths of its lines, as there may be
        // no font to write them with where the tests are run.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void Calculate_OfPagesOfText_IsNoneAsDifferentOnesWouldLookAlike(int seed)
        {
            var random = new Random(seed);

            using var page = new MagickImage(MagickColors.White, 1200, 1600);

            var lines = new ImageMagick.Drawing.Drawables().FillColor(new MagickColor("#555555"));

            for (int y = 120; y < 1480; y += 48)
            {
                // The last line of a paragraph is shorter, and there's a gap after it.
                bool last = random.Next(6) == 0;

                lines.Rectangle(100, y, last ? 100 + random.Next(200, 800) : 1100 - random.Next(0, 60), y + 22);

                if (last) y += 48;
            }

            lines.Draw(page);

            Assert.Equal(MediaFingerprint.None, MediaFingerprint.Calculate(page));
        }

        [Theory]
        [InlineData(100, 100)]
        [InlineData(900, 200)]
        [InlineData(500, 1200)]
        public void Calculate_OfALittleOnABlankSheet_IsNone(int x, int y)
        {
            using var sheet = new MagickImage(MagickColors.White, 1200, 1600);

            new ImageMagick.Drawing.Drawables().FillColor(MagickColors.Red).Rectangle(x, y, x + 120, y + 120).Draw(sheet);

            Assert.Equal(MediaFingerprint.None, MediaFingerprint.Calculate(sheet));
        }

        [Fact]
        public void Calculate_AlwaysLeavesEnoughBitsSetAndClear()
        {
            foreach (int seed in Enumerable.Range(1, 12))
            {
                using var scene = Scene(seed);
                int bits = System.Numerics.BitOperations.PopCount(Convert.ToUInt64(Fingerprint(scene), 16));

                Assert.InRange(bits, MediaFingerprint.MinimumBits, 64 - MediaFingerprint.MinimumBits);
            }
        }

        [Fact]
        public void Distance_CountsTheBitsThatDiffer()
        {
            Assert.Equal(0, MediaFingerprint.Distance("ef7f1f43c1f1f0f0", "ef7f1f43c1f1f0f0"));
            Assert.Equal(1, MediaFingerprint.Distance("ef7f1f43c1f1f0f0", "ef7f1f43c1f1f0f1"));
            Assert.Equal(64, MediaFingerprint.Distance("0000000000000000", "ffffffffffffffff"));
        }

        [Fact]
        public void Distance_OfWhatIsNoFingerprint_IsNull()
        {
            Assert.Null(MediaFingerprint.Distance(null, "ef7f1f43c1f1f0f0"));
            Assert.Null(MediaFingerprint.Distance(MediaFingerprint.None, "ef7f1f43c1f1f0f0"));
            Assert.Null(MediaFingerprint.Distance("ef7f", "ef7f1f43c1f1f0f0"));
        }

        // ── Videos, by the frames taken of them at even steps through their length ────────────────

        // The frames of a video made up of a scene each, and those of a copy of it of another size
        // and compression.
        private static List<byte[]> Frames(int video, int count, uint width = 480, uint height = 272, uint quality = 90)
        {
            var frames = new List<byte[]>();

            for (int index = 0; index < count; index++)
            {
                using var frame = Scene(video * 100 + index, 480, 272);

                frame.Resize(new MagickGeometry(width, height) { IgnoreAspectRatio = true });
                frame.Format = MagickFormat.Jpeg;
                frame.Quality = quality;

                frames.Add(frame.ToByteArray());
            }

            return frames;
        }

        [Theory]
        [InlineData(24)]
        [InlineData(20)]
        [InlineData(8)]
        [InlineData(5)]
        [InlineData(2)]
        public void Calculate_OfTheFramesOfACopyOfAVideo_StaysWithinTheTolerance(int count)
        {
            string original = MediaFingerprint.Calculate(Frames(1, count))!;

            Assert.NotEqual(MediaFingerprint.None, original);
            Assert.InRange(MediaFingerprint.Distance(original, MediaFingerprint.Calculate(Frames(1, count, 160, 90, 40)))!.Value, 0, MediaFingerprint.VideoTolerance);
        }

        [Fact]
        public void Calculate_OfTheFramesOfDifferentVideos_IsWellBeyondTheTolerance()
        {
            var fingerprints = Enumerable.Range(1, 8).Select(video => MediaFingerprint.Calculate(Frames(video, 24))!).ToList();

            for (int i = 0; i < fingerprints.Count; i++)
            {
                for (int j = i + 1; j < fingerprints.Count; j++)
                {
                    Assert.True(MediaFingerprint.Distance(fingerprints[i], fingerprints[j]) > 2 * MediaFingerprint.VideoTolerance, $"{i} and {j}: {fingerprints[i]} {fingerprints[j]}");
                }
            }
        }

        [Fact]
        public void Calculate_OfASingleFrame_IsTheFingerprintOfItAsAPhoto()
        {
            var frames = Frames(3, 1);

            using var photo = new MagickImage(frames[0]);

            Assert.Equal(MediaFingerprint.Calculate(photo), MediaFingerprint.Calculate(frames));
        }

        [Fact]
        public void Calculate_OfFramesInAnotherOrder_IsAnotherOne()
        {
            var frames = Frames(4, 24);
            string original = MediaFingerprint.Calculate(frames)!;

            frames.Reverse();

            Assert.True(MediaFingerprint.Distance(original, MediaFingerprint.Calculate(frames)) > MediaFingerprint.VideoTolerance);
        }

        [Fact]
        public void Calculate_OfNoFrames_IsNullSoItIsTriedAgain()
        {
            Assert.Null(MediaFingerprint.Calculate(new List<byte[]>()));
        }

        [Fact]
        public void Calculate_OfBlackFrames_IsNone()
        {
            using var black = new MagickImage(MagickColors.Black, 480, 272) { Format = MagickFormat.Jpeg };

            Assert.Equal(MediaFingerprint.None, MediaFingerprint.Calculate(Enumerable.Repeat(black.ToByteArray(), 24).ToList()));
        }

        [Fact]
        public void Hash_OfGivenShadesOfGray_IsPinned()
        {
            // Every row brighter to the left in its first half and to the right in its second.
            byte[] row = [200, 150, 100, 50, 0, 50, 100, 150, 200];

            Assert.Equal("f0f0f0f0f0f0f0f0", MediaFingerprint.Hash([.. Enumerable.Repeat(row, 8).SelectMany(values => values)]));
        }
    }
}
