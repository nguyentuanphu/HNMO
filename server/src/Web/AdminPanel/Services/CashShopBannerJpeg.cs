// <copyright file="CashShopBannerJpeg.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Buffers.Binary;
using System.IO;
using BitMiracle.LibJpeg.Classic;
using HNMO.Interfaces;

/// <summary>
/// Reads and writes JPEG pictures with LibJpeg.NET, which is managed code without unsafe parts. The file's segments are looked
/// at first, so the library never sees a picture with too many pixels, too many scans or a colour format it can't turn into RGB.
/// </summary>
internal static class CashShopBannerJpeg
{
    // A progressive picture has about ten scans. Each one goes over the whole picture, so many of them would keep the server busy.
    private const int MaximumScans = 30;

    /// <summary>Reads the picture, turned the way its camera says.</summary>
    /// <param name="bytes">The file.</param>
    /// <returns>The picture in the banner's size.</returns>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    /// <exception cref="CashShopBannerRefusedException">The picture has too many pixels or is a CMYK picture.</exception>
    public static CashShopBannerCanvas Read(byte[] bytes)
    {
        var orientation = Inspect(bytes);
        var decoder = new jpeg_decompress_struct(new StrictErrors());
        using var stream = new MemoryStream(bytes, writable: false);
        decoder.jpeg_stdio_src(stream);
        decoder.jpeg_read_header(true);
        CashShopBannerConverter.CheckSize(decoder.Image_width, decoder.Image_height);
        decoder.Out_color_space = J_COLOR_SPACE.JCS_RGB;
        decoder.jpeg_start_decompress();
        if (decoder.Output_components != 3)
        {
            throw new InvalidDataException("The picture has an unknown colour format.");
        }

        var canvas = new CashShopBannerCanvas(decoder.Output_width, decoder.Output_height, orientation);
        var rows = new[] { new byte[decoder.Output_width * 3] };
        while (decoder.Output_scanline < decoder.Output_height)
        {
            var y = decoder.Output_scanline;
            if (decoder.jpeg_read_scanlines(rows, 1) != 1)
            {
                throw new InvalidDataException("The picture ends too early.");
            }

            for (var x = 0; x < decoder.Output_width; x++)
            {
                canvas.Add(x, y, rows[0][x * 3], rows[0][(x * 3) + 1], rows[0][(x * 3) + 2]);
            }
        }

        return canvas;
    }

    /// <summary>Writes a baseline JPEG without any extra data, which every client can read.</summary>
    /// <param name="rows">The rows of red, green and blue bytes in the banner's size.</param>
    /// <param name="quality">The quality (1-100).</param>
    /// <returns>The file.</returns>
    public static byte[] Write(byte[][] rows, int quality)
    {
        var encoder = new jpeg_compress_struct(new StrictErrors());
        using var stream = new MemoryStream();
        encoder.jpeg_stdio_dest(stream);
        encoder.Image_width = CashShopBannerStore.Width;
        encoder.Image_height = CashShopBannerStore.Height;
        encoder.Input_components = 3;
        encoder.In_color_space = J_COLOR_SPACE.JCS_RGB;
        encoder.jpeg_set_defaults();
        encoder.jpeg_set_quality(quality, true);

        // Full colour resolution: small coloured letters stay sharp.
        encoder.Component_info[0].H_samp_factor = 1;
        encoder.Component_info[0].V_samp_factor = 1;
        encoder.jpeg_start_compress(true);
        encoder.jpeg_write_scanlines(rows, rows.Length);
        encoder.jpeg_finish_compress();
        return stream.ToArray();
    }

    // Walks over the segments: size, colours, number of scans, and the EXIF orientation.
    private static int Inspect(byte[] bytes)
    {
        var orientation = 1;
        var hasFrame = false;
        var scans = 0;
        var position = 2;
        while (position + 1 < bytes.Length)
        {
            if (bytes[position] != 0xFF || bytes[position + 1] is 0x00 or 0xFF or 0x01 or (>= 0xD0 and <= 0xD8))
            {
                position++; // picture data, fill bytes and markers without a length
                continue;
            }

            var marker = bytes[position + 1];
            if (marker == 0xD9)
            {
                break;
            }

            if (position + 4 > bytes.Length)
            {
                throw new InvalidDataException("The file ends too early.");
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position + 2));
            if (length < 2 || position + 2 + length > bytes.Length)
            {
                throw new InvalidDataException("A segment is longer than the file.");
            }

            var content = bytes.AsSpan(position + 4, length - 2);
            position += 2 + length;
            if (marker == 0xDA && ++scans > MaximumScans)
            {
                throw new InvalidDataException("The picture has too many scans.");
            }

            if (marker == 0xE1 && !hasFrame && ReadOrientation(content) is { } value)
            {
                orientation = value;
            }

            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (hasFrame || content.Length < 6)
                {
                    throw new InvalidDataException("The frame header isn't valid.");
                }

                hasFrame = true;
                CashShopBannerConverter.CheckSize(BinaryPrimitives.ReadUInt16BigEndian(content[3..]), BinaryPrimitives.ReadUInt16BigEndian(content[1..]));
                if (content[5] == 4)
                {
                    throw new CashShopBannerRefusedException(CashShopBannerRefusal.Cmyk);
                }

                if (content[5] is not (1 or 3))
                {
                    throw new InvalidDataException("The picture has an unknown colour format.");
                }
            }
        }

        return hasFrame && scans > 0 ? orientation : throw new InvalidDataException("There is no picture in the file.");
    }

    private static int? ReadOrientation(ReadOnlySpan<byte> content)
    {
        const int orientationTag = 0x0112;
        if (content.Length < 14 || !content.StartsWith("Exif\0\0"u8))
        {
            return null;
        }

        var tiff = content[6..];
        var isLittleEndian = tiff[0] == 'I';
        var directory = ReadUInt32(tiff[4..], isLittleEndian);
        if (directory > tiff.Length - 2)
        {
            return null;
        }

        var count = ReadUInt16(tiff[(int)directory..], isLittleEndian);
        for (var i = 0; i < count; i++)
        {
            var entry = (int)directory + 2 + (i * 12);
            if (entry + 12 > tiff.Length)
            {
                return null;
            }

            if (ReadUInt16(tiff[entry..], isLittleEndian) == orientationTag)
            {
                return ReadUInt16(tiff[(entry + 8)..], isLittleEndian);
            }
        }

        return null;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, bool isLittleEndian) =>
        isLittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, bool isLittleEndian) =>
        isLittleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);

    /// <summary>
    /// Stops at the first error instead of writing to the console, and also where the library would go on with grey areas
    /// because picture data is missing or damaged. Harmless oddities (extra bytes between segments) are accepted.
    /// </summary>
    private sealed class StrictErrors : jpeg_error_mgr
    {
        /// <inheritdoc />
        public override void error_exit() => throw new InvalidDataException(this.format_message());

        /// <inheritdoc />
        public override void output_message()
        {
        }

        /// <inheritdoc />
        public override void emit_message(int msg_level)
        {
            if (msg_level >= 0)
            {
                return;
            }

            var message = this.format_message();
            if (message == this.GetMessageText((int)J_MESSAGE_CODE.JWRN_HIT_MARKER)
                || message == this.GetMessageText((int)J_MESSAGE_CODE.JWRN_HUFF_BAD_CODE)
                || message == this.GetMessageText((int)J_MESSAGE_CODE.JWRN_ARITH_BAD_CODE))
            {
                throw new InvalidDataException(message);
            }
        }
    }
}
