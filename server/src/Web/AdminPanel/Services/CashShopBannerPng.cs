// <copyright file="CashShopBannerPng.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

/// <summary>
/// Reads PNG pictures of every kind the PNG standard has: grey, colour, palette and transparent, 1 to 16 bits, interlaced or
/// not. It unpacks row by row and stops after the last row, so a small file can't fill the memory.
/// </summary>
internal static class CashShopBannerPng
{
    private static readonly (int X, int Y, int StepX, int StepY)[] WholePicture = [(0, 0, 1, 1)];

    private static readonly (int X, int Y, int StepX, int StepY)[] InterlacedPasses =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    /// <summary>Gets the first bytes of every PNG file.</summary>
    public static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Reads the picture.</summary>
    /// <param name="bytes">The file.</param>
    /// <returns>The picture in the banner's size.</returns>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    /// <exception cref="EndOfStreamException">The file ends too early.</exception>
    /// <exception cref="CashShopBannerRefusedException">The picture has too many pixels.</exception>
    public static CashShopBannerCanvas Read(byte[] bytes)
    {
        var (header, palette, transparency, data) = ReadChunks(bytes);
        CashShopBannerConverter.CheckSize(header.Width, header.Height);
        var canvas = new CashShopBannerCanvas(header.Width, header.Height, 1);
        using (data)
        using (var unpacked = new ZLibStream(data, CompressionMode.Decompress))
        {
            foreach (var pass in header.IsInterlaced ? InterlacedPasses : WholePicture)
            {
                ReadPass(unpacked, header, palette, transparency, pass, canvas);
            }

            // Reading on makes the stream check the checksum, when the data ends here as it should.
            _ = unpacked.ReadByte();
        }

        return canvas;
    }

    private static (Header Header, byte[] Palette, byte[] Transparency, MemoryStream Data) ReadChunks(byte[] bytes)
    {
        Header? header = null;
        byte[] palette = [];
        byte[] transparency = [];
        var data = new MemoryStream();
        var position = Signature.Length;
        while (position + 12L <= bytes.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(position));
            if (length > bytes.Length - position - 12)
            {
                throw new InvalidDataException("A chunk is longer than the file.");
            }

            var type = bytes.AsSpan(position + 4, 4);
            var content = bytes.AsSpan(position + 8, (int)length);
            position += 12 + (int)length;
            if (type.SequenceEqual("IHDR"u8))
            {
                header = Header.Read(content);
            }
            else if (header is null)
            {
                throw new InvalidDataException("The header must come first.");
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = content.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                transparency = content.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                data.Write(content);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
        }

        if (header is null || data.Length == 0 || (header.ColorType == 3 && palette.Length < 3))
        {
            throw new InvalidDataException("A part of the picture is missing.");
        }

        data.Position = 0;
        return (header, palette, transparency, data);
    }

    private static void ReadPass(Stream unpacked, Header header, byte[] palette, byte[] transparency, (int X, int Y, int StepX, int StepY) pass, CashShopBannerCanvas canvas)
    {
        var width = (header.Width - pass.X + pass.StepX - 1) / pass.StepX;
        var height = (header.Height - pass.Y + pass.StepY - 1) / pass.StepY;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var bitsPerPixel = header.Channels * header.BitDepth;
        var bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        var row = new byte[((width * (long)bitsPerPixel) + 7) / 8];
        var previous = new byte[row.Length];
        for (var y = 0; y < height; y++)
        {
            var filter = unpacked.ReadByte();
            unpacked.ReadExactly(row);
            Unfilter(filter, row, previous, bytesPerPixel);
            for (var x = 0; x < width; x++)
            {
                AddPixel(header, palette, transparency, row, x, pass.X + (x * pass.StepX), pass.Y + (y * pass.StepY), canvas);
            }

            (row, previous) = (previous, row);
        }
    }

    private static void Unfilter(int filter, byte[] row, byte[] previous, int bytesPerPixel)
    {
        if (filter is < 0 or > 4)
        {
            throw new InvalidDataException("Unknown filter.");
        }

        for (var i = 0; filter > 0 && i < row.Length; i++)
        {
            var left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0;
            var above = previous[i];
            var aboveLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
            row[i] += (byte)(filter switch
            {
                1 => left,
                2 => above,
                3 => (left + above) / 2,
                _ => Predict(left, above, aboveLeft),
            });
        }
    }

    private static int Predict(int left, int above, int aboveLeft)
    {
        var distanceLeft = Math.Abs(above - aboveLeft);
        var distanceAbove = Math.Abs(left - aboveLeft);
        var distanceAboveLeft = Math.Abs(left + above - (2 * aboveLeft));
        return distanceLeft <= distanceAbove && distanceLeft <= distanceAboveLeft
            ? left
            : distanceAbove <= distanceAboveLeft ? above : aboveLeft;
    }

    private static void AddPixel(Header header, byte[] palette, byte[] transparency, byte[] row, int column, int x, int y, CashShopBannerCanvas canvas)
    {
        var sample = column * header.Channels;
        var first = Sample(header, row, sample);
        switch (header.ColorType)
        {
            case 0:
                canvas.Add(x, y, ToByte(header, first), ToByte(header, first), ToByte(header, first), IsClear(transparency, first) ? (byte)0 : (byte)255);
                break;
            case 2:
                var green = Sample(header, row, sample + 1);
                var blue = Sample(header, row, sample + 2);
                canvas.Add(x, y, ToByte(header, first), ToByte(header, green), ToByte(header, blue), IsClear(transparency, first, green, blue) ? (byte)0 : (byte)255);
                break;
            case 3:
                if ((first * 3) + 2 >= palette.Length)
                {
                    throw new InvalidDataException("A colour is missing in the palette.");
                }

                canvas.Add(x, y, palette[first * 3], palette[(first * 3) + 1], palette[(first * 3) + 2], first < transparency.Length ? transparency[first] : (byte)255);
                break;
            case 4:
                canvas.Add(x, y, ToByte(header, first), ToByte(header, first), ToByte(header, first), ToByte(header, Sample(header, row, sample + 1)));
                break;
            default:
                canvas.Add(x, y, ToByte(header, first), ToByte(header, Sample(header, row, sample + 1)), ToByte(header, Sample(header, row, sample + 2)), ToByte(header, Sample(header, row, sample + 3)));
                break;
        }
    }

    // The one colour that is transparent in a picture without an alpha channel.
    private static bool IsClear(ReadOnlySpan<byte> transparency, params ReadOnlySpan<int> samples)
    {
        if (transparency.Length < samples.Length * 2)
        {
            return false;
        }

        for (var i = 0; i < samples.Length; i++)
        {
            if (BinaryPrimitives.ReadUInt16BigEndian(transparency[(i * 2)..]) != samples[i])
            {
                return false;
            }
        }

        return true;
    }

    private static int Sample(Header header, byte[] row, int index) => header.BitDepth switch
    {
        8 => row[index],
        16 => (row[index * 2] << 8) | row[(index * 2) + 1],
        var bits => (row[index * bits / 8] >> (8 - bits - (index * bits % 8))) & ((1 << bits) - 1),
    };

    private static byte ToByte(Header header, int sample) => header.BitDepth switch
    {
        8 => (byte)sample,
        16 => (byte)(sample >> 8),
        var bits => (byte)(sample * 255 / ((1 << bits) - 1)),
    };

    private sealed record Header(int Width, int Height, int BitDepth, int ColorType, bool IsInterlaced)
    {
        public int Channels => this.ColorType switch
        {
            2 => 3,
            4 => 2,
            6 => 4,
            _ => 1,
        };

        public static Header Read(ReadOnlySpan<byte> content)
        {
            if (content.Length < 13)
            {
                throw new InvalidDataException("The header is too short.");
            }

            var width = BinaryPrimitives.ReadInt32BigEndian(content);
            var height = BinaryPrimitives.ReadInt32BigEndian(content[4..]);
            var (bitDepth, colorType) = ((int)content[8], (int)content[9]);
            var isKnown = colorType switch
            {
                0 => bitDepth is 1 or 2 or 4 or 8 or 16,
                3 => bitDepth is 1 or 2 or 4 or 8,
                2 or 4 or 6 => bitDepth is 8 or 16,
                _ => false,
            };
            if (width <= 0 || height <= 0 || !isKnown || content[10] != 0 || content[11] != 0 || content[12] > 1)
            {
                throw new InvalidDataException("The header isn't valid.");
            }

            return new Header(width, height, bitDepth, colorType, content[12] == 1);
        }
    }
}
