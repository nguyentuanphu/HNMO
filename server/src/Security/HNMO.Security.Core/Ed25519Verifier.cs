// <copyright file="Ed25519Verifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

/// <summary>
/// Pure managed, reflection-free, NativeAOT-compatible RFC 8032 Ed25519 signature verifier and SPKI PEM public-key codec.
/// </summary>
public static class Ed25519Verifier
{
    /// <summary>Length in bytes of a raw Ed25519 public key.</summary>
    public const int PublicKeySize = 32;

    /// <summary>Length in bytes of a raw Ed25519 signature.</summary>
    public const int SignatureSize = 64;

    // SubjectPublicKeyInfo ASN.1 DER prefix for OID 1.3.101.112 (Ed25519), no parameters (RFC 8410):
    // 30 2A (SEQUENCE 42) 30 05 (SEQUENCE 5) 06 03 2B 65 70 (OID) 03 21 00 (BIT STRING 33, 0 unused).
    internal static readonly byte[] Ed25519SpkiPrefix =
    [
        0x30, 0x2A, 0x30, 0x05, 0x06, 0x03, 0x2B, 0x65, 0x70, 0x03, 0x21, 0x00,
    ];

    // Rare non-RFC-8410 variant carrying an explicit ASN.1 NULL parameter in AlgorithmIdentifier.
    private static readonly byte[] Ed25519SpkiWithNullPrefix =
    [
        0x30, 0x2C, 0x30, 0x07, 0x06, 0x03, 0x2B, 0x65, 0x70, 0x05, 0x00, 0x03, 0x21, 0x00,
    ];

    internal static readonly BigInteger PrimeP = (BigInteger.One << 255) - 19;

    internal static readonly BigInteger GroupOrderL = (BigInteger.One << 252)
        + BigInteger.Parse("27742317777372353535851937790883648493", CultureInfo.InvariantCulture);

    private static readonly BigInteger CurveD = Mod(
        -new BigInteger(121665) * BigInteger.ModPow(121666, PrimeP - 2, PrimeP),
        PrimeP);

    private static readonly BigInteger TwoD = Mod(2 * CurveD, PrimeP);

    private static readonly BigInteger SqrtMinusOne = BigInteger.ModPow(2, (PrimeP - 1) >> 2, PrimeP);

    private static readonly BigInteger PMinus5Div8 = (PrimeP - 5) >> 3;

    private static readonly ExtPoint IdentityPoint = new(BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);

    internal static readonly ExtPoint BasePointB = CreateBasePoint();

    /// <summary>
    /// Computes the 16-character lowercase hex key identifier (SHA-256 prefix of SPKI DER bytes) for a PEM public key.
    /// </summary>
    /// <param name="publicKeyPem">The Ed25519 public key in PEM format.</param>
    /// <returns>The 16-character lowercase hex key id, or <see langword="null"/> if invalid.</returns>
    public static string? ComputeKeyId(ReadOnlySpan<byte> publicKeyPem)
    {
        Span<byte> raw = stackalloc byte[PublicKeySize];
        return TryParsePemPublicKey(publicKeyPem, raw, out var keyId) ? keyId : null;
    }

    /// <summary>
    /// Parses an Ed25519 SubjectPublicKeyInfo PEM block into its 32-byte raw public key and 16-hex-char key identifier.
    /// </summary>
    /// <param name="publicKeyPem">The UTF-8 PEM bytes.</param>
    /// <param name="rawPublicKey">Destination buffer receiving 32 public key bytes.</param>
    /// <param name="keyId">Outputs the 16-character lowercase hex SHA-256 prefix of the DER bytes.</param>
    /// <returns><see langword="true"/> if valid Ed25519 SPKI PEM; otherwise <see langword="false"/>.</returns>
    public static bool TryParsePemPublicKey(ReadOnlySpan<byte> publicKeyPem, Span<byte> rawPublicKey, out string? keyId)
    {
        keyId = null;
        if (publicKeyPem.IsEmpty || rawPublicKey.Length < PublicKeySize)
        {
            return false;
        }

        string pemText;
        try
        {
            pemText = Encoding.UTF8.GetString(publicKeyPem);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        var pemSpan = pemText.AsSpan();
        if (!PemEncoding.TryFind(pemSpan, out var fields))
        {
            return false;
        }

        if (!pemSpan[fields.Label].Equals("PUBLIC KEY", StringComparison.Ordinal))
        {
            return false;
        }

        var b64Slice = pemSpan[fields.Base64Data];
        Span<byte> derBuffer = stackalloc byte[64];
        if (!Convert.TryFromBase64Chars(b64Slice, derBuffer, out var derLength))
        {
            return false;
        }

        var der = derBuffer[..derLength];
        if (!TryDecodeSpkiDer(der, rawPublicKey))
        {
            return false;
        }

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(der, hash);
        keyId = Convert.ToHexString(hash[..8]).ToLowerInvariant();
        return true;
    }

    /// <summary>
    /// Decodes an Ed25519 ASN.1 DER SubjectPublicKeyInfo into its 32-byte raw public key.
    /// </summary>
    /// <param name="spkiDer">The DER-encoded SubjectPublicKeyInfo.</param>
    /// <param name="rawPublicKey">Destination span of at least 32 bytes.</param>
    /// <returns><see langword="true"/> when <paramref name="spkiDer"/> encodes an Ed25519 key.</returns>
    public static bool TryDecodeSpkiDer(ReadOnlySpan<byte> spkiDer, Span<byte> rawPublicKey)
    {
        if (rawPublicKey.Length < PublicKeySize)
        {
            return false;
        }

        if (spkiDer.Length == Ed25519SpkiPrefix.Length + PublicKeySize
            && spkiDer[..Ed25519SpkiPrefix.Length].SequenceEqual(Ed25519SpkiPrefix))
        {
            spkiDer.Slice(Ed25519SpkiPrefix.Length, PublicKeySize).CopyTo(rawPublicKey);
            return true;
        }

        if (spkiDer.Length == Ed25519SpkiWithNullPrefix.Length + PublicKeySize
            && spkiDer[..Ed25519SpkiWithNullPrefix.Length].SequenceEqual(Ed25519SpkiWithNullPrefix))
        {
            spkiDer.Slice(Ed25519SpkiWithNullPrefix.Length, PublicKeySize).CopyTo(rawPublicKey);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Verifies an Ed25519 signature over <paramref name="message"/> using a PEM-encoded SPKI public key.
    /// </summary>
    /// <param name="message">Signed message bytes.</param>
    /// <param name="signature">Raw 64-byte signature.</param>
    /// <param name="publicKeyPem">PEM-encoded Ed25519 public key.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public static bool VerifyPem(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKeyPem)
    {
        Span<byte> rawKey = stackalloc byte[PublicKeySize];
        if (!TryParsePemPublicKey(publicKeyPem, rawKey, out _))
        {
            return false;
        }

        return VerifyRaw(message, signature, rawKey);
    }

    /// <summary>
    /// Verifies an Ed25519 signature over <paramref name="domainPrefix"/> concatenated with <paramref name="payload"/> using a PEM public key.
    /// </summary>
    /// <param name="domainPrefix">Domain separation prefix bytes.</param>
    /// <param name="payload">Signed payload bytes.</param>
    /// <param name="signature">Raw 64-byte signature.</param>
    /// <param name="publicKeyPem">PEM-encoded Ed25519 public key.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public static bool VerifyDomainSeparatedPem(
        ReadOnlySpan<byte> domainPrefix,
        ReadOnlySpan<byte> payload,
        ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> publicKeyPem)
    {
        Span<byte> rawKey = stackalloc byte[PublicKeySize];
        if (!TryParsePemPublicKey(publicKeyPem, rawKey, out _))
        {
            return false;
        }

        return VerifyDomainSeparatedRaw(domainPrefix, payload, signature, rawKey);
    }

    /// <summary>
    /// Verifies a raw Ed25519 signature over <paramref name="message"/> with a 32-byte public key.
    /// </summary>
    /// <param name="message">Signed message bytes.</param>
    /// <param name="signature">Raw 64-byte signature.</param>
    /// <param name="publicKey32">Raw 32-byte Ed25519 public key.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public static bool VerifyRaw(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKey32)
        => VerifyDomainSeparatedRaw(ReadOnlySpan<byte>.Empty, message, signature, publicKey32);

    /// <summary>
    /// Verifies a raw Ed25519 signature over <paramref name="domainPrefix"/> + <paramref name="payload"/> with a 32-byte public key.
    /// </summary>
    /// <param name="domainPrefix">Domain separation prefix bytes.</param>
    /// <param name="payload">Signed payload bytes.</param>
    /// <param name="signature">Raw 64-byte signature.</param>
    /// <param name="publicKey32">Raw 32-byte Ed25519 public key.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public static bool VerifyDomainSeparatedRaw(
        ReadOnlySpan<byte> domainPrefix,
        ReadOnlySpan<byte> payload,
        ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> publicKey32)
    {
        if (signature.Length != SignatureSize || publicKey32.Length != PublicKeySize)
        {
            return false;
        }

        if (!TryDecodePoint(publicKey32, out var pointA))
        {
            return false;
        }

        var rBytes = signature[..PublicKeySize];
        if (!TryDecodePoint(rBytes, out var pointR))
        {
            return false;
        }

        var s = new BigInteger(signature[PublicKeySize..], isUnsigned: true, isBigEndian: false);
        if (s.Sign < 0 || s >= GroupOrderL)
        {
            return false;
        }

        Span<byte> digest = stackalloc byte[64];
        using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            hasher.AppendData(rBytes);
            hasher.AppendData(publicKey32);
            if (!domainPrefix.IsEmpty)
            {
                hasher.AppendData(domainPrefix);
            }

            hasher.AppendData(payload);
            hasher.GetHashAndReset(digest);
        }

        var k = new BigInteger(digest, isUnsigned: true, isBigEndian: false) % GroupOrderL;
        var lhs = ScalarMultiply(BasePointB, s);
        var rhs = AddPoints(pointR, ScalarMultiply(pointA, k));
        return PointEquals(lhs, rhs);
    }

    private static ExtPoint CreateBasePoint()
    {
        var by = Mod(4 * BigInteger.ModPow(5, PrimeP - 2, PrimeP), PrimeP);
        if (!TryRecoverX(by, 0, out var bx))
        {
            throw new InvalidOperationException("Failed to initialize Ed25519 base point.");
        }

        return new ExtPoint(bx, by, BigInteger.One, Mod(bx * by, PrimeP));
    }

    internal static BigInteger Mod(BigInteger value, BigInteger modulus)
    {
        var remainder = value % modulus;
        return remainder.Sign < 0 ? remainder + modulus : remainder;
    }

    private static bool TryDecodePoint(ReadOnlySpan<byte> encoded, out ExtPoint point)
    {
        if (encoded.Length != PublicKeySize)
        {
            point = default;
            return false;
        }

        Span<byte> yBytes = stackalloc byte[PublicKeySize];
        encoded.CopyTo(yBytes);
        var signBit = (yBytes[31] >> 7) & 1;
        yBytes[31] &= 0x7F;

        var y = new BigInteger(yBytes, isUnsigned: true, isBigEndian: false);
        if (y >= PrimeP || !TryRecoverX(y, signBit, out var x))
        {
            point = default;
            return false;
        }

        point = new ExtPoint(x, y, BigInteger.One, Mod(x * y, PrimeP));
        return true;
    }

    private static bool TryRecoverX(BigInteger y, int signBit, out BigInteger x)
    {
        var y2 = Mod(y * y, PrimeP);
        var u = Mod(y2 - BigInteger.One, PrimeP);
        var v = Mod((CurveD * y2) + BigInteger.One, PrimeP);
        var v3 = Mod(v * v * v, PrimeP);
        var v7 = Mod(v3 * v3 * v, PrimeP);
        var uv7 = Mod(u * v7, PrimeP);

        x = Mod(u * v3 * BigInteger.ModPow(uv7, PMinus5Div8, PrimeP), PrimeP);
        var vx2 = Mod(v * x * x, PrimeP);
        if (vx2 != u)
        {
            if (vx2 == Mod(-u, PrimeP))
            {
                x = Mod(x * SqrtMinusOne, PrimeP);
            }
            else
            {
                x = BigInteger.Zero;
                return false;
            }
        }

        if (x.IsZero && signBit == 1)
        {
            return false;
        }

        if ((x.IsEven ? 0 : 1) != signBit)
        {
            x = PrimeP - x;
        }

        return true;
    }

    private static ExtPoint AddPoints(in ExtPoint p1, in ExtPoint p2)
    {
        var a = Mod((p1.Y - p1.X) * (p2.Y - p2.X), PrimeP);
        var b = Mod((p1.Y + p1.X) * (p2.Y + p2.X), PrimeP);
        var c = Mod(p1.T * TwoD * p2.T, PrimeP);
        var d = Mod(p1.Z * 2 * p2.Z, PrimeP);
        var e = Mod(b - a, PrimeP);
        var f = Mod(d - c, PrimeP);
        var g = Mod(d + c, PrimeP);
        var h = Mod(b + a, PrimeP);

        return new ExtPoint(
            Mod(e * f, PrimeP),
            Mod(g * h, PrimeP),
            Mod(f * g, PrimeP),
            Mod(e * h, PrimeP));
    }

    internal static ExtPoint ScalarMultiply(ExtPoint point, BigInteger scalar)
    {
        var acc = IdentityPoint;
        var addend = point;
        var remaining = scalar;

        while (!remaining.IsZero)
        {
            if (!remaining.IsEven)
            {
                acc = AddPoints(acc, addend);
            }

            remaining >>= 1;
            if (!remaining.IsZero)
            {
                addend = AddPoints(addend, addend);
            }
        }

        return acc;
    }

    private static bool PointEquals(in ExtPoint p1, in ExtPoint p2)
    {
        var x1 = Mod(p1.X * p2.Z, PrimeP);
        var x2 = Mod(p2.X * p1.Z, PrimeP);
        var y1 = Mod(p1.Y * p2.Z, PrimeP);
        var y2 = Mod(p2.Y * p1.Z, PrimeP);
        return x1 == x2 && y1 == y2;
    }

    internal static bool EncodePoint(in ExtPoint point, Span<byte> destination)
    {
        if (destination.Length < PublicKeySize)
        {
            return false;
        }

        var zInv = BigInteger.ModPow(point.Z, PrimeP - 2, PrimeP);
        var x = Mod(point.X * zInv, PrimeP);
        var y = Mod(point.Y * zInv, PrimeP);

        destination[..PublicKeySize].Clear();
        if (!y.TryWriteBytes(destination[..PublicKeySize], out _, isUnsigned: true, isBigEndian: false))
        {
            return false;
        }

        if (!x.IsEven)
        {
            destination[31] |= 0x80;
        }

        return true;
    }

    internal readonly struct ExtPoint
    {
        public ExtPoint(BigInteger x, BigInteger y, BigInteger z, BigInteger t)
        {
            this.X = x;
            this.Y = y;
            this.Z = z;
            this.T = t;
        }

        public BigInteger X { get; }

        public BigInteger Y { get; }

        public BigInteger Z { get; }

        public BigInteger T { get; }
    }
}
