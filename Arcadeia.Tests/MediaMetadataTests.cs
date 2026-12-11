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
    /// Tests what's read of the profiles of a photo for its details, on photos made up and written
    /// for the purpose with the profiles a camera or a phone would have written.
    /// </summary>
    public class MediaMetadataTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "arcadeia-metadata-" + Guid.NewGuid().ToString("N"));

        public MediaMetadataTests()
        {
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            Directory.Delete(_folder, true);
            GC.SuppressFinalize(this);
        }

        private static Rational[] Degrees(uint degrees, uint minutes, double seconds)
        {
            return [new Rational(degrees, 1), new Rational(minutes, 1), new Rational((uint)Math.Round(seconds * 100), 100)];
        }

        // A photo written with the profiles given, of the format given
        private string Photo(Action<ExifProfile>? exif = null, Action<IptcProfile>? iptc = null, MagickFormat format = MagickFormat.Jpeg, string extension = "jpg")
        {
            using var image = new MagickImage(MagickColors.SteelBlue, 64, 48) { Format = format };

            if (exif != null)
            {
                var profile = new ExifProfile();
                exif(profile);
                image.SetProfile(profile);
            }

            if (iptc != null)
            {
                var profile = new IptcProfile();
                iptc(profile);
                image.SetProfile(profile);
            }

            string path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + "." + extension);
            image.Write(path);

            return path;
        }

        [Fact]
        public void ReadPhoto_ReadsTheCameraAndTheExposure()
        {
            var path = Photo(exif: profile =>
            {
                profile.SetValue(ExifTag.Make, "FUJIFILM");
                profile.SetValue(ExifTag.Model, "X-T5\0\0\0");
                profile.SetValue(ExifTag.LensModel, "XF23mmF1.4 R LM WR   ");
                profile.SetValue(ExifTag.Software, "Digital Camera X-T5 Ver2.00");
                profile.SetValue(ExifTag.FNumber, new Rational(28, 10));
                profile.SetValue(ExifTag.ExposureTime, new Rational(1, 250));
                profile.SetValue(ExifTag.ISOSpeedRatings, [400]);
                profile.SetValue(ExifTag.FocalLength, new Rational(23, 1));
                profile.SetValue(ExifTag.FocalLengthIn35mmFilm, (ushort)35);
                profile.SetValue(ExifTag.ExposureBiasValue, new SignedRational(-2, 3));
                profile.SetValue(ExifTag.Flash, (ushort)16);
                profile.SetValue(ExifTag.ExposureProgram, (ushort)3);
                profile.SetValue(ExifTag.MeteringMode, (ushort)5);
                profile.SetValue(ExifTag.WhiteBalance, (ushort)0);
                profile.SetValue(ExifTag.ColorSpace, (ushort)1);
                profile.SetValue(ExifTag.OffsetTimeOriginal, "+01:00");
                profile.SetValue(ExifTag.Artist, "Someone");
                profile.SetValue(ExifTag.Copyright, "© Someone");
            });

            var metadata = MediaMetadata.ReadPhoto(path);

            Assert.NotNull(metadata);
            Assert.Equal("FUJIFILM", metadata.Make);
            Assert.Equal("X-T5", metadata.Model);
            Assert.Equal("XF23mmF1.4 R LM WR", metadata.Lens);
            Assert.Equal("Digital Camera X-T5 Ver2.00", metadata.Software);
            Assert.Equal(2.8, metadata.Aperture!.Value, 6);
            Assert.Equal(0.004, metadata.ExposureTime!.Value, 6);
            Assert.Equal(400, metadata.Iso);
            Assert.Equal(23, metadata.FocalLength!.Value, 6);
            Assert.Equal(35, metadata.FocalLength35mm);
            Assert.Equal(-2.0 / 3, metadata.ExposureBias!.Value, 6);
            Assert.False(metadata.Flash);
            Assert.Equal("Aperture priority", metadata.ExposureProgram);
            Assert.Equal("Pattern", metadata.MeteringMode);
            Assert.Equal("Auto", metadata.WhiteBalance);
            Assert.Equal("sRGB", metadata.ColorSpace);
            Assert.Equal("+01:00", metadata.TimeZone);
            Assert.Equal("Someone", metadata.Artist);
            Assert.Equal("© Someone", metadata.Copyright);
            Assert.Null(metadata.Latitude);
            Assert.Null(metadata.Longitude);
        }

        [Fact]
        public void ReadPhoto_ReadsTheFlashFired()
        {
            var metadata = MediaMetadata.ReadPhoto(Photo(exif: profile => profile.SetValue(ExifTag.Flash, (ushort)0x19)));

            Assert.True(metadata?.Flash);
        }

        [Fact]
        public void PhotoLocation_ReadsWhereAPhotoWasTakenOfItsProfile()
        {
            var profile = new ExifProfile();

            profile.SetValue(ExifTag.GPSLatitude, Degrees(33, 51, 24.48));
            profile.SetValue(ExifTag.GPSLatitudeRef, "S");
            profile.SetValue(ExifTag.GPSLongitude, Degrees(151, 12, 55.08));
            profile.SetValue(ExifTag.GPSLongitudeRef, "E");

            var location = MediaMetadata.PhotoLocation(profile);

            Assert.True(location.Valid);
            Assert.Equal(-33.8568, location.Latitude!.Value, 5);
            Assert.Equal(151.2153, location.Longitude!.Value, 5);
        }

        [Fact]
        public void PhotoLocation_OfAProfileThatDoesNotSayOrOfNone_IsNone()
        {
            Assert.Equal(new LocationType(), MediaMetadata.PhotoLocation(null));
            Assert.Equal(new LocationType(), MediaMetadata.PhotoLocation(new ExifProfile()));

            // One alone of the two it takes is none
            var half = new ExifProfile();

            half.SetValue(ExifTag.GPSLatitude, Degrees(33, 51, 24.48));
            half.SetValue(ExifTag.GPSLatitudeRef, "S");

            Assert.False(MediaMetadata.PhotoLocation(half).Valid);
        }

        [Theory]
        [InlineData("N", "E", 59.329444, 18.068611)]
        [InlineData("S", "W", -59.329444, -18.068611)]
        [InlineData("s", "w", -59.329444, -18.068611)]
        public void ReadPhoto_ReadsTheLocationOnEitherSide(string latitudeReference, string longitudeReference, double latitude, double longitude)
        {
            var path = Photo(exif: profile =>
            {
                profile.SetValue(ExifTag.GPSLatitude, Degrees(59, 19, 46));
                profile.SetValue(ExifTag.GPSLatitudeRef, latitudeReference);
                profile.SetValue(ExifTag.GPSLongitude, Degrees(18, 4, 7));
                profile.SetValue(ExifTag.GPSLongitudeRef, longitudeReference);
                profile.SetValue(ExifTag.GPSAltitude, new Rational(2850, 100));
                profile.SetValue(ExifTag.GPSAltitudeRef, (byte)0);
                profile.SetValue(ExifTag.GPSImgDirection, new Rational(27050, 100));
            });

            var metadata = MediaMetadata.ReadPhoto(path);

            Assert.Equal(latitude, metadata!.Latitude!.Value, 5);
            Assert.Equal(longitude, metadata.Longitude!.Value, 5);
            Assert.Equal(28.5, metadata.Altitude!.Value, 6);
            Assert.Equal(270.5, metadata.Direction!.Value, 6);
        }

        [Fact]
        public void ReadPhoto_ReadsAnAltitudeBelowTheSeaLevel()
        {
            var path = Photo(exif: profile =>
            {
                profile.SetValue(ExifTag.GPSLatitude, Degrees(31, 30, 0));
                profile.SetValue(ExifTag.GPSLatitudeRef, "N");
                profile.SetValue(ExifTag.GPSLongitude, Degrees(35, 30, 0));
                profile.SetValue(ExifTag.GPSLongitudeRef, "E");
                profile.SetValue(ExifTag.GPSAltitude, new Rational(430, 1));
                profile.SetValue(ExifTag.GPSAltitudeRef, (byte)1);
            });

            Assert.Equal(-430, MediaMetadata.ReadPhoto(path)!.Altitude);
        }

        [Fact]
        public void ReadPhoto_TakesNoLocationOfAHalfOrABrokenOne()
        {
            var withoutReference = Photo(exif: profile =>
            {
                profile.SetValue(ExifTag.GPSLatitude, Degrees(59, 19, 46));
                profile.SetValue(ExifTag.GPSLongitude, Degrees(18, 4, 7));
                profile.SetValue(ExifTag.GPSLongitudeRef, "E");
                profile.SetValue(ExifTag.GPSAltitude, new Rational(10, 1));
            });

            var metadata = MediaMetadata.ReadPhoto(withoutReference);

            Assert.Null(metadata!.Latitude);
            Assert.Null(metadata.Longitude);
            Assert.Null(metadata.Altitude);

            Assert.Null(MediaMetadata.Coordinate([new Rational(59, 0), new Rational(0, 1), new Rational(0, 1)], "N", "N", "S", 90));
            Assert.Null(MediaMetadata.Coordinate([new Rational(95, 1), new Rational(0, 1), new Rational(0, 1)], "N", "N", "S", 90));
            Assert.Null(MediaMetadata.Coordinate([new Rational(59, 1)], "N", "N", "S", 90));
        }

        [Fact]
        public void ReadPhoto_ReadsTheCaptionAndTheKeywordsOfTheIptcProfile()
        {
            var path = Photo(iptc: profile =>
            {
                profile.SetValue(IptcTag.Caption, "The harbour at dusk");
                profile.SetValue(IptcTag.Byline, "Someone Else");
                profile.SetValue(IptcTag.Keyword, "harbour");
                profile.SetValue(IptcTag.Keyword, "dusk");
            });

            var metadata = MediaMetadata.ReadPhoto(path);

            Assert.Equal("The harbour at dusk", metadata!.Caption);
            Assert.Equal("Someone Else", metadata.Artist);
            Assert.Equal(["harbour", "dusk"], metadata.Keywords!);
        }

        [Fact]
        public void ReadPhoto_PrefersTheExifToTheIptc()
        {
            var path = Photo(exif: profile => profile.SetValue(ExifTag.Artist, "Of The Exif"),
                             iptc: profile => profile.SetValue(IptcTag.Byline, "Of The Iptc"));

            Assert.Equal("Of The Exif", MediaMetadata.ReadPhoto(path)!.Artist);
        }

        // The EXIF of a TIFF photo is in its own tags, of which ImageMagick makes no profile, so
        // it isn't read of one.
        [Theory]
        [InlineData(MagickFormat.Jpeg, "jpg")]
        [InlineData(MagickFormat.Png, "png")]
        [InlineData(MagickFormat.WebP, "webp")]
        public void ReadPhoto_ReadsTheExifOfEachFormat(MagickFormat format, string extension)
        {
            var path = Photo(exif: profile => profile.SetValue(ExifTag.Model, "X-T5"), format: format, extension: extension);

            Assert.Equal("X-T5", MediaMetadata.ReadPhoto(path)?.Model);
        }

        [Fact]
        public void ReadPhoto_OfAPhotoWithoutProfiles_ReadsNothingOfThem()
        {
            var metadata = MediaMetadata.ReadPhoto(Photo());

            Assert.NotNull(metadata);
            Assert.Null(metadata.Make);
            Assert.Null(metadata.Latitude);
            Assert.Null(metadata.Keywords);
            Assert.Equal(8, metadata.BitDepth);
        }

        [Fact]
        public void ReadPhoto_OfWhatIsNoPhoto_ReadsNothing()
        {
            string path = Path.Combine(_folder, "broken.jpg");
            File.WriteAllText(path, "not a photo");

            Assert.Null(MediaMetadata.ReadPhoto(path));
            Assert.Null(MediaMetadata.ReadPhoto(Path.Combine(_folder, "missing.jpg")));
        }

        // An ICC profile of nothing but the description tag given, after the 128 bytes of its header
        private static byte[] Icc(byte[] tag)
        {
            var profile = new List<byte>(new byte[128]);

            profile.AddRange(BigEndian(1));
            profile.AddRange("desc"u8.ToArray());
            profile.AddRange(BigEndian(144));
            profile.AddRange(BigEndian((uint)tag.Length));
            profile.AddRange(tag);

            return [.. profile];
        }

        private static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

        [Fact]
        public void IccDescription_ReadsTheTextOfAVersion2Profile()
        {
            byte[] text = System.Text.Encoding.ASCII.GetBytes("sRGB IEC61966-2.1\0");
            byte[] tag = [.. "desc"u8.ToArray(), 0, 0, 0, 0, .. BigEndian((uint)text.Length), .. text];

            Assert.Equal("sRGB IEC61966-2.1", MediaMetadata.IccDescription(Icc(tag)));
        }

        [Fact]
        public void IccDescription_ReadsTheFirstLanguageOfAVersion4Profile()
        {
            byte[] text = System.Text.Encoding.BigEndianUnicode.GetBytes("Display P3");
            byte[] tag = [.. "mluc"u8.ToArray(), 0, 0, 0, 0, .. BigEndian(1), .. BigEndian(12), .. "enUS"u8.ToArray(), .. BigEndian((uint)text.Length), .. BigEndian(28), .. text];

            Assert.Equal("Display P3", MediaMetadata.IccDescription(Icc(tag)));
        }

        [Fact]
        public void IccDescription_OfABrokenProfile_IsNothing()
        {
            Assert.Null(MediaMetadata.IccDescription(null));
            Assert.Null(MediaMetadata.IccDescription(new byte[64]));
            Assert.Null(MediaMetadata.IccDescription(Icc([.. "mluc"u8.ToArray(), 0, 0, 0, 0, .. BigEndian(1), .. BigEndian(12), .. "enUS"u8.ToArray(), .. BigEndian(400), .. BigEndian(28)])));
            Assert.Null(MediaMetadata.IccDescription(Icc([.. "XYZ "u8.ToArray(), 0, 0, 0, 0, 0, 0, 0, 0])));

            // a tag said to be larger than the whole of the memory, which would wrap around in 32 bits
            var oversized = Icc([.. "mluc"u8.ToArray(), 0, 0, 0, 0, .. BigEndian(1), .. BigEndian(12), .. "enUS"u8.ToArray(), .. BigEndian(20), .. BigEndian(28)]);
            oversized[140] = oversized[141] = oversized[142] = oversized[143] = 0xFF;
            Assert.Null(MediaMetadata.IccDescription(oversized));

            // a tag starting beyond the end of the profile
            var outside = Icc([.. "desc"u8.ToArray(), 0, 0, 0, 0]);
            outside[136] = outside[137] = 0x7F;
            Assert.Null(MediaMetadata.IccDescription(outside));
        }

        [Fact]
        public void Text_LeavesOutThePadding()
        {
            Assert.Null(MediaMetadata.Text(null));
            Assert.Null(MediaMetadata.Text("\0\0  "));
            Assert.Equal("Canon", MediaMetadata.Text("Canon\0 "));
        }
    }
}
