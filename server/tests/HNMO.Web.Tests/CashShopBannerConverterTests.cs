// <copyright file="CashShopBannerConverterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using BitMiracle.LibJpeg.Classic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;

/// <summary>Tests the conversion of the host's picture into the cash shop banner (<see cref="CashShopBannerConverter"/>).</summary>
[TestFixture]
public class CashShopBannerConverterTests
{
    private static readonly (int R, int G, int B) Red = (230, 20, 20);
    private static readonly (int R, int G, int B) Green = (20, 200, 20);
    private static readonly (int R, int G, int B) Blue = (20, 20, 230);
    private static readonly (int R, int G, int B) White = (240, 240, 240);
    private static readonly (int R, int G, int B) Black = (0, 0, 0);

    /// <summary>Colour pictures of every kind come out with the right colours in the right places.</summary>
    /// <param name="picture">The file.</param>
    [TestCase(CashShopBannerPictures.BaselineJpeg, TestName = "Colours_baseline_JPG")]
    [TestCase(CashShopBannerPictures.ProgressiveJpeg, TestName = "Colours_progressive_JPG")]
    [TestCase(CashShopBannerPictures.RestartMarkersJpeg, TestName = "Colours_JPG_with_restart_markers")]
    [TestCase(CashShopBannerPictures.ColourPng, TestName = "Colours_PNG")]
    [TestCase(CashShopBannerPictures.PalettePng, TestName = "Colours_palette_PNG")]
    [TestCase(CashShopBannerPictures.SixteenBitPng, TestName = "Colours_16_bit_PNG")]
    [TestCase(CashShopBannerPictures.InterlacedPng, TestName = "Colours_interlaced_PNG")]
    [TestCase(CashShopBannerPictures.InterlacedPalettePng, TestName = "Colours_interlaced_palette_PNG")]
    public void ColourPicture(string picture) => AssertCorners(Convert(picture), Red, Green, Blue, White);

    /// <summary>Transparent parts become black.</summary>
    /// <param name="picture">The file.</param>
    [TestCase(CashShopBannerPictures.AlphaPng, TestName = "Transparent_PNG")]
    [TestCase(CashShopBannerPictures.PaletteAlphaPng, TestName = "Transparent_palette_PNG")]
    [TestCase(CashShopBannerPictures.InterlacedSixteenBitAlphaPng, TestName = "Transparent_interlaced_16_bit_PNG")]
    public void TransparentPicture(string picture) => AssertCorners(Convert(picture), Red, Green, Black, White);

    /// <summary>Grey and black-and-white pictures work.</summary>
    /// <param name="picture">The file.</param>
    /// <param name="topLeft">The grey value top left.</param>
    /// <param name="topRight">The grey value top right.</param>
    /// <param name="bottomLeft">The grey value bottom left.</param>
    /// <param name="bottomRight">The grey value bottom right.</param>
    [TestCase(CashShopBannerPictures.GreyJpeg, 83, 126, 44, 240, TestName = "Grey_JPG")]
    [TestCase(CashShopBannerPictures.GreyPng, 83, 126, 44, 240, TestName = "Grey_PNG")]
    [TestCase(CashShopBannerPictures.BlackWhitePng, 0, 255, 0, 255, TestName = "Black_and_white_1_bit_PNG")]
    public void GreyPicture(string picture, int topLeft, int topRight, int bottomLeft, int bottomRight) =>
        AssertCorners(Convert(picture), (topLeft, topLeft, topLeft), (topRight, topRight, topRight), (bottomLeft, bottomLeft, bottomLeft), (bottomRight, bottomRight, bottomRight));

    /// <summary>A photo which a phone stored turned or mirrored (EXIF orientation 2 to 8) comes out upright.</summary>
    /// <param name="picture">The file.</param>
    [TestCase(CashShopBannerPictures.TurnedJpeg2, TestName = "Orientation_2")]
    [TestCase(CashShopBannerPictures.TurnedJpeg3, TestName = "Orientation_3")]
    [TestCase(CashShopBannerPictures.TurnedJpeg4, TestName = "Orientation_4")]
    [TestCase(CashShopBannerPictures.TurnedJpeg5, TestName = "Orientation_5")]
    [TestCase(CashShopBannerPictures.TurnedJpeg6, TestName = "Orientation_6")]
    [TestCase(CashShopBannerPictures.TurnedJpeg7, TestName = "Orientation_7")]
    [TestCase(CashShopBannerPictures.TurnedJpeg8, TestName = "Orientation_8")]
    public void TurnedPhotoIsUpright(string picture) => AssertCorners(Convert(picture), Red, Green, Blue, White);

    /// <summary>The camera's data (place, model, comments) isn't in the banner.</summary>
    [Test]
    public void ExtraDataIsRemoved()
    {
        var banner = Convert(CashShopBannerPictures.TurnedJpeg6);
        Assert.That(banner.AsSpan().IndexOf("Exif"u8), Is.EqualTo(-1));
    }

    /// <summary>A CMYK JPG gets its own explanation.</summary>
    [Test]
    public void CmykIsRefused() => AssertRefused(System.Convert.FromBase64String(CashShopBannerPictures.CmykJpeg), CashShopBannerRefusal.Cmyk);

    /// <summary>The smallest picture, and extreme shapes, are converted.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    [TestCase(1, 1)]
    [TestCase(1, 4000)]
    [TestCase(4000, 1)]
    [TestCase(152, 62)]
    [TestCase(1919, 1081)]
    public void AnySize(int width, int height)
    {
        var (image, refusal) = CashShopBannerConverter.Convert(BuildGreyPng(width, height, width * height));
        Assert.That(refusal, Is.EqualTo(CashShopBannerRefusal.None));
        Assert.That(CashShopBannerStore.IsBannerImage(image), Is.True);
    }

    /// <summary>Even a picture of pure noise, the worst case for JPEG, stays below 64 KB.</summary>
    [Test]
    public void NoiseStaysBelowTheLimit()
    {
        var random = new Random(1);
        var pixels = new byte[(152 + 1) * 62];
        random.NextBytes(pixels);
        for (var y = 0; y < 62; y++)
        {
            pixels[y * 153] = 0;
        }

        var (image, _) = CashShopBannerConverter.Convert(BuildPng(152, 62, 8, 0, pixels));
        Assert.That(image, Is.Not.Null);
        Assert.That(image!.Length, Is.LessThan(64 * 1024));
    }

    /// <summary>Files which aren't pictures are refused, whatever their name says.</summary>
    [Test]
    public void OtherFilesAreRefused()
    {
        AssertRefused([], CashShopBannerRefusal.Empty);
        AssertRefused("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(), CashShopBannerRefusal.UnknownType);
        AssertRefused("GIF89a"u8.ToArray(), CashShopBannerRefusal.UnknownType);
        AssertRefused([0xFF, 0xD8], CashShopBannerRefusal.UnknownType);
        AssertRefused([0xFF, 0xD8, 0xFF], CashShopBannerRefusal.Damaged);
        AssertRefused(CashShopBannerPng.Signature.ToArray(), CashShopBannerRefusal.Damaged);
        AssertRefused(new byte[CashShopBannerConverter.MaximumUploadBytes + 1], CashShopBannerRefusal.FileTooLarge);
    }

    /// <summary>A tiny file that says it has a huge picture is refused before memory is used for it.</summary>
    [Test]
    public void HugePictureIsRefusedBeforeUnpacking()
    {
        var jpeg = System.Convert.FromBase64String(CashShopBannerPictures.ProgressiveJpeg);
        var frame = jpeg.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xC2]);
        jpeg.AsSpan(frame + 5, 4).Fill(0xFF);
        byte[][] files =
        [
            jpeg,
            BuildGreyPng(int.MaxValue, int.MaxValue, 10),
            BuildGreyPng(16_385, 1, 10),
            BuildGreyPng(6000, 4001, 10),
        ];

        foreach (var file in files)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            AssertRefused(file, CashShopBannerRefusal.TooManyPixels);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1_000_000));
        }
    }

    /// <summary>A small file which unpacks to far more data than its picture needs isn't unpacked to the end.</summary>
    [Test]
    public void PackedBombIsNotUnpacked()
    {
        var file = BuildGreyPng(10, 10, 400_000_000);
        Assert.That(file, Has.Length.LessThan(CashShopBannerConverter.MaximumUploadBytes));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        CashShopBannerConverter.Convert(file);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(10_000_000));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
    }

    /// <summary>A JPG whose thousands of scans would keep the server busy is refused at once.</summary>
    [Test]
    public void TooManyScansAreRefused()
    {
        var jpeg = System.Convert.FromBase64String(CashShopBannerPictures.ProgressiveJpeg);
        var lastScan = jpeg.AsSpan().LastIndexOf((ReadOnlySpan<byte>)[0xFF, 0xDA]);
        var scan = jpeg[lastScan..^2];
        var file = jpeg[..^2].Concat(Enumerable.Repeat(scan, 5000).SelectMany(s => s)).Concat(jpeg[^2..]).ToArray();
        AssertRefused(file, CashShopBannerRefusal.Damaged);
    }

    /// <summary>A file cut off at any place gives a refusal or a picture, never an error; cut off picture data is refused.</summary>
    /// <param name="picture">The file.</param>
    [TestCase(CashShopBannerPictures.BaselineJpeg, TestName = "Cut_off_JPG")]
    [TestCase(CashShopBannerPictures.ProgressiveJpeg, TestName = "Cut_off_progressive_JPG")]
    [TestCase(CashShopBannerPictures.TurnedJpeg6, TestName = "Cut_off_photo")]
    [TestCase(CashShopBannerPictures.InterlacedSixteenBitAlphaPng, TestName = "Cut_off_PNG")]
    public void CutOffFile(string picture)
    {
        var file = System.Convert.FromBase64String(picture);
        for (var length = 0; length < file.Length; length++)
        {
            Assert.DoesNotThrow(() => CashShopBannerConverter.Convert(file[..length]), $"{length} bytes");
        }

        AssertRefused(file[..(file.Length * 3 / 4)], CashShopBannerRefusal.Damaged);
    }

    /// <summary>Thousands of damaged files give a refusal or a valid banner, and none takes long.</summary>
    [Test]
    public void DamagedFilesNeverFailOrHang()
    {
        string[] pictures =
        [
            CashShopBannerPictures.BaselineJpeg, CashShopBannerPictures.ProgressiveJpeg, CashShopBannerPictures.RestartMarkersJpeg, CashShopBannerPictures.TurnedJpeg8,
            CashShopBannerPictures.GreyJpeg, CashShopBannerPictures.InterlacedPalettePng, CashShopBannerPictures.PaletteAlphaPng, CashShopBannerPictures.AlphaPng,
        ];
        var random = new Random(354);
        foreach (var picture in pictures)
        {
            var original = System.Convert.FromBase64String(picture);
            for (var round = 0; round < 400; round++)
            {
                var file = (byte[])original.Clone();
                for (var change = random.Next(1, 6); change > 0; change--)
                {
                    file[random.Next(2, file.Length)] = (byte)random.Next(256);
                }

                var watch = Stopwatch.StartNew();
                var (image, refusal) = CashShopBannerConverter.Convert(file);
                Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)));
                Assert.That(image is not null, Is.EqualTo(refusal == CashShopBannerRefusal.None));
                Assert.That(image is null || CashShopBannerStore.IsBannerImage(image), Is.True);
            }
        }
    }

    private static byte[] Convert(string picture)
    {
        var (image, refusal) = CashShopBannerConverter.Convert(System.Convert.FromBase64String(picture));
        Assert.That(refusal, Is.EqualTo(CashShopBannerRefusal.None));
        Assert.That(CashShopBannerStore.IsBannerImage(image), Is.True);
        return image!;
    }

    private static void AssertRefused(byte[] file, CashShopBannerRefusal expected)
    {
        var (image, refusal) = CashShopBannerConverter.Convert(file);
        Assert.That(refusal, Is.EqualTo(expected));
        Assert.That(image, Is.Null);
    }

    private static void AssertCorners(byte[] jpeg, params (int R, int G, int B)[] expected)
    {
        var decoder = new jpeg_decompress_struct();
        using var stream = new MemoryStream(jpeg);
        decoder.jpeg_stdio_src(stream);
        decoder.jpeg_read_header(true);
        decoder.jpeg_start_decompress();
        var rows = Enumerable.Range(0, decoder.Output_height).Select(_ => new byte[decoder.Output_width * 3]).ToArray();
        while (decoder.Output_scanline < decoder.Output_height)
        {
            var row = new[] { rows[decoder.Output_scanline] };
            decoder.jpeg_read_scanlines(row, 1);
        }

        (int X, int Y)[] places = [(30, 12), (120, 12), (30, 50), (120, 50)];
        for (var i = 0; i < places.Length; i++)
        {
            var (x, y) = places[i];
            var actual = rows[y].AsSpan(x * 3, 3).ToArray().Select(b => (int)b).ToArray();
            Assert.That(actual, Is.EqualTo(new[] { expected[i].R, expected[i].G, expected[i].B }).Within(12), $"corner {i}");
        }
    }

    // A grey PNG whose packed data has the given number of zero bytes, whatever the header says.
    private static byte[] BuildGreyPng(int width, int height, long dataBytes)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var block = new byte[81920];
            for (var left = dataBytes + height; left > 0; left -= block.Length)
            {
                zlib.Write(block, 0, (int)Math.Min(left, block.Length));
                if (height == int.MaxValue)
                {
                    break;
                }
            }
        }

        return BuildPngFile(width, height, 8, 0, packed.ToArray());
    }

    private static byte[] BuildPng(int width, int height, byte bitDepth, byte colorType, byte[] rows)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(rows);
        }

        return BuildPngFile(width, height, bitDepth, colorType, packed.ToArray());
    }

    private static byte[] BuildPngFile(int width, int height, byte bitDepth, byte colorType, byte[] data)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = bitDepth;
        header[9] = colorType;
        using var file = new MemoryStream();
        file.Write(CashShopBannerPng.Signature);
        WriteChunk(file, "IHDR"u8, header);
        WriteChunk(file, "IDAT"u8, data);
        WriteChunk(file, "IEND"u8, []);
        return file.ToArray();
    }

    // The checksums stay empty: the reader doesn't look at them.
    private static void WriteChunk(Stream file, ReadOnlySpan<byte> type, byte[] content)
    {
        var number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, content.Length);
        file.Write(number);
        file.Write(type);
        file.Write(content);
        file.Write(new byte[4]);
    }
}
