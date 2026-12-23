// <copyright file="ScramSha256Verifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Generates PostgreSQL-compatible <c>SCRAM-SHA-256</c> password verifiers (RFC 5802 / RFC 7677)
/// so DDL statements like <c>CREATE ROLE</c> never emit plaintext passwords into SQL scripts or logs.
/// </summary>
public static class ScramSha256Verifier
{
    /// <summary>Default PBKDF2-HMAC-SHA256 iteration count matching PostgreSQL's default.</summary>
    public const int DefaultIterations = 4096;

    /// <summary>Default CSPRNG salt length in bytes.</summary>
    public const int SaltLengthBytes = 16;

    private const int KeyLengthBytes = 32;

    /// <summary>Creates a <c>SCRAM-SHA-256</c> verifier using a freshly generated 16-byte CSPRNG salt.</summary>
    /// <param name="password">Role password to derive a verifier from.</param>
    /// <param name="iterations">PBKDF2 iteration count (default 4096).</param>
    /// <returns>PostgreSQL verifier string (<c>SCRAM-SHA-256$&lt;iter&gt;:&lt;salt&gt;$&lt;storedKey&gt;:&lt;serverKey&gt;</c>).</returns>
    public static string CreateVerifier(string password, int iterations = DefaultIterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLengthBytes);
        try
        {
            return CreateVerifier(password, salt, iterations);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
        }
    }

    /// <summary>Creates a deterministic <c>SCRAM-SHA-256</c> verifier for the supplied salt and iteration count.</summary>
    /// <param name="password">Role password to derive a verifier from.</param>
    /// <param name="salt">Non-empty salt bytes.</param>
    /// <param name="iterations">PBKDF2 iteration count (must be positive).</param>
    /// <returns>PostgreSQL verifier string (<c>SCRAM-SHA-256$&lt;iter&gt;:&lt;salt&gt;$&lt;storedKey&gt;:&lt;serverKey&gt;</c>).</returns>
    public static string CreateVerifier(string password, ReadOnlySpan<byte> salt, int iterations = DefaultIterations)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (salt.IsEmpty)
        {
            throw new ArgumentException("SCRAM salt must not be empty.", nameof(salt));
        }

        if (iterations < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), "Iteration count must be at least 1.");
        }

        var normalized = SaslPrep(password);
        var passwordBytes = Encoding.UTF8.GetBytes(normalized);
        var saltedPassword = new byte[KeyLengthBytes];
        byte[]? clientKey = null;
        byte[]? storedKey = null;
        byte[]? serverKey = null;

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, saltedPassword, iterations, HashAlgorithmName.SHA256);
            clientKey = HMACSHA256.HashData(saltedPassword, "Client Key"u8);
            storedKey = SHA256.HashData(clientKey);
            serverKey = HMACSHA256.HashData(saltedPassword, "Server Key"u8);

            return $"SCRAM-SHA-256${iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(storedKey)}:{Convert.ToBase64String(serverKey)}";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(saltedPassword);
            if (clientKey is not null)
            {
                CryptographicOperations.ZeroMemory(clientKey);
            }

            if (storedKey is not null)
            {
                CryptographicOperations.ZeroMemory(storedKey);
            }

            if (serverKey is not null)
            {
                CryptographicOperations.ZeroMemory(serverKey);
            }
        }
    }

    /// <summary>
    /// Applies RFC 4013 SASLprep mapping matching PostgreSQL <c>pg_saslprep</c> for valid Unicode passwords:
    /// maps RFC 3454 Table C.1.2 non-ASCII spaces to ASCII space (<c>U+0020</c>), removes Table B.1 characters
    /// commonly mapped to nothing, and normalizes to Unicode NFKC (<see cref="NormalizationForm.FormKC"/>).
    /// </summary>
    private static string SaslPrep(string input)
    {
        var buffer = new char[input.Length];
        var len = 0;
        try
        {
            foreach (var ch in input)
            {
                if (IsMappedToNothingB1(ch))
                {
                    continue;
                }

                buffer[len++] = IsNonAsciiSpaceC12(ch) ? ' ' : ch;
            }

            return new string(buffer, 0, len).Normalize(NormalizationForm.FormKC);
        }
        finally
        {
            Array.Clear(buffer, 0, buffer.Length);
        }
    }

    private static bool IsNonAsciiSpaceC12(char ch) =>
        ch is '\u00A0'
            or '\u1680'
            or (>= '\u2000' and <= '\u200A')
            or '\u202F'
            or '\u205F'
            or '\u3000';

    private static bool IsMappedToNothingB1(char ch) =>
        ch is '\u00AD'
            or '\u034F'
            or '\u1806'
            or (>= '\u180B' and <= '\u180D')
            or (>= '\u200B' and <= '\u200D')
            or '\u2060'
            or (>= '\uFE00' and <= '\uFE0F')
            or '\uFEFF';
}
