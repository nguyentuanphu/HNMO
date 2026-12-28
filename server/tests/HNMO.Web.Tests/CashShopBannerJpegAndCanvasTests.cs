// <copyright file="CashShopBannerJpegAndCanvasTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="CashShopBannerCanvas"/> and <see cref="CashShopBannerJpeg"/>.</summary>
[TestFixture]
public sealed class CashShopBannerJpegAndCanvasTests
{
    [Test]
    public void WriteAndRead_RoundTripsBannerAndAcceptsMaximumDimensions()
    {
        var rows = new byte[CashShopBannerStore.Height][];
        for (var y = 0; y < CashShopBannerStore.Height; y++)
        {
            rows[y] = new byte[CashShopBannerStore.Width * 3];
            for (var x = 0; x < CashShopBannerStore.Width; x++)
            {
                rows[y][x * 3] = (byte)(x % 256);
                rows[y][(x * 3) + 1] = (byte)(y * 4);
                rows[y][(x * 3) + 2] = 128;
            }
        }

        var jpeg = CashShopBannerJpeg.Write(rows, quality: 90);
        Assert.That(jpeg.Length, Is.GreaterThan(100));

        var canvas = CashShopBannerJpeg.Read(jpeg);
        var decoded = canvas.ToRows();
        Assert.That(decoded.Length, Is.EqualTo(CashShopBannerStore.Height));
        Assert.That(decoded[0].Length, Is.EqualTo(CashShopBannerStore.Width * 3));
    }

    [Test]
    public void Canvas_PremultipliesAlphaOntoBlack_AndRotatesExifOrientations()
    {
        var transparent = new CashShopBannerCanvas(2, 2, orientation: 1);
        transparent.Add(0, 0, red: 200, green: 100, blue: 50, alpha: 0);
        transparent.Add(1, 0, red: 200, green: 100, blue: 50, alpha: 255);
        transparent.Add(0, 1, red: 0, green: 0, blue: 0, alpha: 255);
        transparent.Add(1, 1, red: 0, green: 0, blue: 0, alpha: 255);

        var rows = transparent.ToRows();
        Assert.That(rows[0][0], Is.EqualTo(0));
        Assert.That(rows[0][1], Is.EqualTo(0));
        Assert.That(rows[0][2], Is.EqualTo(0));
        Assert.That(rows[0][^3], Is.EqualTo(200));

        // Orientation 6 swaps width/height (90 deg CW): top-left source (0,0) moves to top-right.
        var rotated = new CashShopBannerCanvas(2, 2, orientation: 6);
        rotated.Add(0, 0, red: 250, green: 10, blue: 20, alpha: 255);
        var rotatedRows = rotated.ToRows();
        Assert.That(rotatedRows[0][^3], Is.EqualTo(250));
        Assert.That(rotatedRows[0][0], Is.EqualTo(0));
    }

    [Test]
    public void Read_RefusesCorruptDataAndCmykAndTooManyScans()
    {
        Assert.Throws<InvalidDataException>(() => CashShopBannerJpeg.Read([0x00, 0x01, 0x02]));

        // Minimal valid SOI + SOF0 with 4 components (CMYK) + EOI
        byte[] cmyk =
        [
            0xFF, 0xD8,
            0xFF, 0xC0, 0x00, 0x14, 0x08, 0x00, 0x02, 0x00, 0x02, 0x04,
            0x01, 0x11, 0x00,
            0x02, 0x11, 0x00,
            0x03, 0x11, 0x00,
            0x04, 0x11, 0x00,
            0xFF, 0xD9,
        ];
        var ex = Assert.Throws<CashShopBannerRefusedException>(() => CashShopBannerJpeg.Read(cmyk));
        Assert.That(ex!.Refusal, Is.EqualTo(CashShopBannerRefusal.Cmyk));

        // More than 30 SOS markers
        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8]);
        for (var i = 0; i < 31; i++)
        {
            ms.Write([0xFF, 0xDA, 0x00, 0x02]);
        }

        ms.Write([0xFF, 0xD9]);
        Assert.Throws<InvalidDataException>(() => CashShopBannerJpeg.Read(ms.ToArray()));
    }
}
