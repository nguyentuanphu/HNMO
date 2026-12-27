// <copyright file="VietQr.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Globalization;
using System.Text;

/// <summary>Builds EMVCo / NAPAS 247 VietQR payment payload strings and computes CRC-16/CCITT-FALSE checksums.</summary>
public static class VietQr
{
    private const string Napas247Aid = "A000000727";
    private const string NapasFastTransferService = "QRIBFTTA";
    private const string VndCurrencyNumeric = "704";

    /// <summary>Builds a VietQR payload string for a NAPAS 247 bank account transfer.</summary>
    /// <param name="bin">The 6-digit NAPAS beneficiary bank BIN.</param>
    /// <param name="account">The beneficiary account number.</param>
    /// <param name="amount">The VND transfer amount (<c>&lt;= 0</c> produces a static QR payload).</param>
    /// <param name="accountName">Optional beneficiary display name (sanitized to ASCII and truncated to 25 chars).</param>
    /// <param name="message">Optional transfer description (sanitized to ASCII and truncated to 50 chars).</param>
    /// <returns>The complete EMVCo VietQR string ending in <c>6304XXXX</c>.</returns>
    public static string BuildPayload(
        string bin,
        string account,
        decimal amount = 0,
        string? accountName = null,
        string? message = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bin);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);

        var beneficiary = Tlv("00", bin.Trim()) + Tlv("01", account.Trim());
        var merchantInfo = Tlv("00", Napas247Aid)
            + Tlv("01", beneficiary)
            + Tlv("02", NapasFastTransferService);

        var whole = amount > 0m ? (long)Math.Floor(amount) : 0L;

        var builder = new StringBuilder(160);
        builder.Append(Tlv("00", "01"));
        builder.Append(Tlv("01", whole > 0 ? "12" : "11"));
        builder.Append(Tlv("38", merchantInfo));
        builder.Append(Tlv("53", VndCurrencyNumeric));
        if (whole > 0)
        {
            builder.Append(Tlv("54", whole.ToString(CultureInfo.InvariantCulture)));
        }

        builder.Append(Tlv("58", "VN"));

        var sanitizedName = Cut(SanitizeAscii(accountName), 25);
        if (sanitizedName.Length > 0)
        {
            builder.Append(Tlv("59", sanitizedName));
        }

        var sanitizedMessage = Cut(SanitizeAscii(message), 50);
        if (sanitizedMessage.Length > 0)
        {
            builder.Append(Tlv("62", Tlv("08", sanitizedMessage)));
        }

        builder.Append("6304");
        var body = builder.ToString();
        var crc = Crc16CcittFalse(Encoding.ASCII.GetBytes(body));
        return body + crc.ToString("X4", CultureInfo.InvariantCulture);
    }

    /// <summary>Encodes an EMVCo TLV element (<c>tag + 2-digit length + value</c>).</summary>
    /// <param name="tag">The 2-character ASCII tag.</param>
    /// <param name="value">The element value.</param>
    /// <returns>The encoded TLV string.</returns>
    public static string Tlv(string tag, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "EMVCo TLV field length cannot exceed 99 characters.");
        }

        return string.Concat(tag, value.Length.ToString("D2", CultureInfo.InvariantCulture), value);
    }

    /// <summary>
    /// Sanitizes arbitrary Unicode text to printable ASCII: FormD decomposition, strip combining marks
    /// <c>U+0300..U+036F</c>, map Vietnamese <c>đ/Đ</c> to <c>d/D</c>, replace non-printable ASCII with spaces,
    /// and collapse consecutive whitespace.
    /// </summary>
    /// <param name="text">The input text.</param>
    /// <returns>Clean ASCII text, trimmed.</returns>
    public static string SanitizeAscii(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var decomposed = text.Normalize(NormalizationForm.FormD);
        var filtered = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (ch is >= '\u0300' and <= '\u036F')
            {
                continue;
            }

            var mapped = ch switch
            {
                'đ' => 'd',
                'Đ' => 'D',
                >= '\u0020' and <= '\u007E' => ch,
                _ => ' ',
            };

            filtered.Append(mapped);
        }

        var collapsed = new StringBuilder(filtered.Length);
        var pendingSpace = false;
        for (var i = 0; i < filtered.Length; i++)
        {
            var ch = filtered[i];
            if (ch == ' ')
            {
                if (collapsed.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (pendingSpace)
            {
                collapsed.Append(' ');
                pendingSpace = false;
            }

            collapsed.Append(ch);
        }

        return collapsed.ToString();
    }

    /// <summary>Computes CRC-16/CCITT-FALSE (<c>poly = 0x1021</c>, <c>init = 0xFFFF</c>, no reflection, no final XOR).</summary>
    /// <param name="bytes">The input ASCII bytes.</param>
    /// <returns>The 16-bit CRC checksum.</returns>
    public static ushort Crc16CcittFalse(ReadOnlySpan<byte> bytes)
    {
        ushort crc = 0xFFFF;
        foreach (var b in bytes)
        {
            crc ^= (ushort)(b << 8);
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0
                    ? (ushort)((crc << 1) ^ 0x1021)
                    : (ushort)(crc << 1);
            }
        }

        return crc;
    }

    private static string Cut(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength].TrimEnd();
}
