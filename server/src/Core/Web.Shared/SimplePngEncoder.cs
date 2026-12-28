// <copyright file="SimplePngEncoder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

/// <summary>Managed RGB8 PNG encoder with zero native dependencies.</summary>
public static class SimplePngEncoder
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Encodes an RGB8 pixel buffer to PNG bytes.</summary>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <param name="rgbPixels">Row-major RGB8 bytes (<c>width * height * 3</c>).</param>
    /// <returns>The encoded PNG byte array.</returns>
    public static byte[] EncodeRgb(int width, int height, ReadOnlySpan<byte> rgbPixels)
    {
        using var ms = new MemoryStream();
        EncodeRgbToStream(ms, width, height, rgbPixels);
        return ms.ToArray();
    }

    /// <summary>Encodes an RGB8 pixel buffer as a PNG directly to <paramref name="output"/>.</summary>
    /// <param name="output">The destination stream.</param>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <param name="rgbPixels">Row-major RGB8 bytes (<c>width * height * 3</c>).</param>
    public static void EncodeRgbToStream(Stream output, int width, int height, ReadOnlySpan<byte> rgbPixels)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "PNG dimensions must be positive.");
        }

        var expectedLength = width * height * 3;
        if (rgbPixels.Length < expectedLength)
        {
            throw new ArgumentException($"Expected at least {expectedLength} RGB bytes, got {rgbPixels.Length}.", nameof(rgbPixels));
        }

        output.Write(PngSignature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[..4], (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..8], (uint)height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // truecolor RGB
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(output, "IHDR", ihdr);

        using var idatStream = new MemoryStream();
        using (var zlib = new ZLibStream(idatStream, CompressionLevel.Fastest, leaveOpen: true))
        {
            var stride = width * 3;
            var scanline = new byte[stride + 1];
            scanline[0] = 0;
            for (var y = 0; y < height; y++)
            {
                rgbPixels.Slice(y * stride, stride).CopyTo(scanline.AsSpan(1));
                zlib.Write(scanline);
            }
        }

        WriteChunk(output, "IDAT", idatStream.ToArray());
        WriteChunk(output, "IEND", ReadOnlySpan<byte>.Empty);
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> payload)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header[..4], (uint)payload.Length);
        Encoding.ASCII.GetBytes(type, header[4..8]);
        output.Write(header);
        output.Write(payload);

        var crc = UpdateCrc(0xFFFFFFFFu, header[4..8]);
        crc = UpdateCrc(crc, payload) ^ 0xFFFFFFFFu;
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
