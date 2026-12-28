// <copyright file="AuthenticatorSetupService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using QRCoder;

/// <summary>Generates TOTP secrets, QR SVGs, recovery codes, and verifies RFC 6238 codes (§2.6).</summary>
public sealed class AuthenticatorSetupService
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>Creates a new TOTP enrollment setup for <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The user login name.</param>
    /// <param name="issuer">The issuer display name.</param>
    /// <returns>The enrollment payload.</returns>
    public static AuthenticatorSetup CreateSetup(string loginName, string issuer = "HNMO Admin")
    {
        var secretBytes = RandomNumberGenerator.GetBytes(20);
        var sharedKey = ToBase32(secretBytes);
        var uri = $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(loginName)}?secret={sharedKey}&issuer={Uri.EscapeDataString(issuer)}&digits=6";

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(data).GetGraphic(4);
        return new AuthenticatorSetup(sharedKey, uri, svg);
    }

    /// <summary>Verifies a 6-digit TOTP <paramref name="code"/> against <paramref name="base32Secret"/> within ±1 step.</summary>
    /// <param name="base32Secret">The Base32 shared secret.</param>
    /// <param name="code">The 6-digit TOTP code.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="matchedStep">Outputs the matched 30-second step.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool VerifyTotpCode(string base32Secret, string? code, DateTimeOffset utcNow, out long matchedStep)
    {
        matchedStep = 0;
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var cleanCode = new string([.. code.Where(char.IsDigit)]);
        if (cleanCode.Length != 6)
        {
            return false;
        }

        var key = FromBase32(base32Secret);
        var currentStep = utcNow.ToUnixTimeSeconds() / 30;
        for (var offset = -1; offset <= 1; offset++)
        {
            var step = currentStep + offset;
            if (string.Equals(ComputeTotp(key, step), cleanCode, StringComparison.Ordinal))
            {
                matchedStep = step;
                return true;
            }
        }

        return false;
    }

    /// <summary>Computes the 6-digit TOTP code for <paramref name="key"/> at <paramref name="step"/>.</summary>
    /// <param name="key">The raw secret bytes.</param>
    /// <param name="step">The 30-second time step.</param>
    /// <returns>The 6-digit code string.</returns>
    internal static string ComputeTotp(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(key, counter, hash);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
                     | (hash[offset + 1] << 16)
                     | (hash[offset + 2] << 8)
                     | hash[offset + 3];
        var otp = binary % 1_000_000;
        return otp.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ToBase32(byte[] data)
    {
        var sb = new StringBuilder(((data.Length * 8) + 4) / 5);
        int buffer = 0, bitsLeft = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                sb.Append(Base32Alphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }

        if (bitsLeft > 0)
        {
            sb.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 31]);
        }

        return sb.ToString();
    }

    private static byte[] FromBase32(string base32)
    {
        var clean = new string([.. base32.Where(c => !char.IsWhiteSpace(c) && c != '=')]).ToUpperInvariant();
        var bytes = new List<byte>((clean.Length * 5) / 8);
        int buffer = 0, bitsLeft = 0;
        foreach (var ch in clean)
        {
            var val = Base32Alphabet.IndexOf(ch);
            if (val < 0)
            {
                throw new FormatException("Invalid Base32 character.");
            }

            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bytes.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }

        return [.. bytes];
    }
}
