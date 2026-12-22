// <copyright file="CashShopBannerProcessorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="CashShopBannerProcessor"/> (152x62 JPEG conversion, &lt;64 KB cap, and host-website link validation).
/// </summary>
[TestFixture]
public class CashShopBannerProcessorTests
{
    [Test]
    public void PngUploadIsConvertedTo152x62JpegUnder64Kb()
    {
        var png = BuildMinimalRgbaPng(304, 124);
        var result = CashShopBannerProcessor.ProcessUpload(png, "banner.png", "image/png");

        Assert.That(result.Ok, Is.True, result.Error);
        Assert.That(result.Width, Is.EqualTo(152));
        Assert.That(result.Height, Is.EqualTo(62));
        Assert.That(result.Data.Length, Is.GreaterThan(0).And.LessThanOrEqualTo(CashShopBannerProcessor.MaxOutputBytes));
        Assert.That(result.Data[0], Is.EqualTo(0xFF));
        Assert.That(result.Data[1], Is.EqualTo(0xD8));

        // Round-trip: upload the produced JPEG again and verify it is accepted as 152x62 under 64 KB.
        var roundTrip = CashShopBannerProcessor.ProcessUpload(result.Data, "banner.jpg", "image/jpeg");
        Assert.That(roundTrip.Ok, Is.True, roundTrip.Error);
        Assert.That(roundTrip.Width, Is.EqualTo(152));
        Assert.That(roundTrip.Height, Is.EqualTo(62));
        Assert.That(roundTrip.Data.Length, Is.LessThanOrEqualTo(CashShopBannerProcessor.MaxOutputBytes));
    }

    [Test]
    public void SvgUploadIsRejected()
    {
        var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
        var result = CashShopBannerProcessor.ProcessUpload(svg, "banner.svg", "image/svg+xml");

        Assert.That(result.Ok, Is.False);
    }

    [Test]
    public void LinkValidationAllowsOnlyOwnWebsiteAndRejectsExternalLinks()
    {
        Assert.That(CashShopBannerProcessor.ValidateAndNormalizeLink("", "play.example.com").LinkPath, Is.EqualTo(string.Empty));
        Assert.That(CashShopBannerProcessor.ValidateAndNormalizeLink("#", "play.example.com").LinkPath, Is.EqualTo(string.Empty));

        var rel = CashShopBannerProcessor.ValidateAndNormalizeLink("/topup.html?season=s9", "play.example.com");
        Assert.That(rel.Ok, Is.True);
        Assert.That(rel.LinkPath, Is.EqualTo("/topup.html?season=s9"));

        var sameHost = CashShopBannerProcessor.ValidateAndNormalizeLink("https://play.example.com/topup.html", "play.example.com");
        Assert.That(sameHost.Ok, Is.True);
        Assert.That(sameHost.LinkPath, Is.EqualTo("/topup.html"));

        Assert.That(CashShopBannerProcessor.ValidateAndNormalizeLink("https://muonline.webzen.com/News", "play.example.com").Ok, Is.False);
        Assert.That(CashShopBannerProcessor.ValidateAndNormalizeLink("//evil.com/topup", "play.example.com").Ok, Is.False);
        Assert.That(CashShopBannerProcessor.ValidateAndNormalizeLink("javascript:alert(1)", "play.example.com").Ok, Is.False);
    }

    [Test]
    public void SaveLoadAndDeleteBannerRoundTripsInBrandDirectory()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-banner-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var png = BuildMinimalRgbaPng(152, 62);
            var processed = CashShopBannerProcessor.ProcessUpload(png, "banner.png", "image/png");
            Assert.That(processed.Ok, Is.True);

            var saved = CashShopBannerProcessor.SaveBanner(tempDir, processed.Data, "/topup.html");
            Assert.That(saved.LinkPath, Is.EqualTo("/topup.html"));

            var loadedMeta = CashShopBannerProcessor.LoadMetadata(tempDir);
            Assert.That(loadedMeta, Is.Not.Null);
            Assert.That(loadedMeta!.LinkPath, Is.EqualTo("/topup.html"));

            var loadedBytes = CashShopBannerProcessor.LoadImageBytes(tempDir);
            Assert.That(loadedBytes, Is.EqualTo(processed.Data));

            CashShopBannerProcessor.DeleteBanner(tempDir);
            Assert.That(CashShopBannerProcessor.LoadMetadata(tempDir), Is.Null);
            Assert.That(CashShopBannerProcessor.LoadImageBytes(tempDir), Is.Null);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static byte[] BuildMinimalRgbaPng(int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(ms, "IHDR", ihdr);

        using var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                raw.WriteByte((byte)(x % 256));
                raw.WriteByte((byte)(y % 256));
                raw.WriteByte(120);
                raw.WriteByte(255);
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(zlib);
        }

        WriteChunk(ms, "IDAT", compressed.ToArray());
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        stream.Write([0, 0, 0, 0]);
    }
}
