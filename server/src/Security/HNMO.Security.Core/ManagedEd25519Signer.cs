// <copyright file="ManagedEd25519Signer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Numerics;
using System.Security.Cryptography;

/// <summary>
/// Pure managed, reflection-free, NativeAOT-compatible RFC 8032 Ed25519 key generator and signer
/// reusing <see cref="Ed25519Verifier"/> curve arithmetic (zero external dependencies).
/// </summary>
public static class ManagedEd25519Signer
{
    /// <summary>Length in bytes of an Ed25519 private seed.</summary>
    public const int SeedSize = 32;

    /// <summary>Length in bytes of an RFC 8410 Ed25519 ASN.1 DER SubjectPublicKeyInfo block.</summary>
    public const int SpkiDerSize = 44;

    /// <summary>Generates a cryptographically random 32-byte Ed25519 private seed.</summary>
    /// <returns>A 32-byte CSPRNG seed.</returns>
    public static byte[] GenerateSeed()
    {
        var seed = new byte[SeedSize];
        RandomNumberGenerator.Fill(seed);
        return seed;
    }

    /// <summary>Derives the 32-byte raw Ed25519 public key from a 32-byte private seed.</summary>
    /// <param name="seed32">The 32-byte private seed.</param>
    /// <param name="publicKey32">Destination span receiving the 32-byte encoded public key.</param>
    public static void DerivePublicKey(ReadOnlySpan<byte> seed32, Span<byte> publicKey32)
    {
        if (seed32.Length != SeedSize)
        {
            throw new ArgumentException($"Ed25519 seed must be exactly {SeedSize} bytes.", nameof(seed32));
        }

        if (publicKey32.Length < Ed25519Verifier.PublicKeySize)
        {
            throw new ArgumentException($"Destination buffer must be at least {Ed25519Verifier.PublicKeySize} bytes.", nameof(publicKey32));
        }

        Span<byte> hash = stackalloc byte[64];
        try
        {
            SHA512.HashData(seed32, hash);
            Span<byte> clamped = stackalloc byte[SeedSize];
            try
            {
                hash[..SeedSize].CopyTo(clamped);
                ClampScalar(clamped);
                var scalarA = new BigInteger(clamped, isUnsigned: true, isBigEndian: false);
                var pointA = Ed25519Verifier.ScalarMultiply(Ed25519Verifier.BasePointB, scalarA);
                if (!Ed25519Verifier.EncodePoint(pointA, publicKey32))
                {
                    throw new CryptographicException("Failed to encode Ed25519 public key point.");
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clamped);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hash);
        }
    }

    /// <summary>Encodes a raw 32-byte Ed25519 public key into its 44-byte RFC 8410 DER SubjectPublicKeyInfo representation.</summary>
    /// <param name="publicKey32">Raw 32-byte Ed25519 public key.</param>
    /// <param name="spkiDer44">Destination span of at least 44 bytes.</param>
    public static void EncodeSpkiDer(ReadOnlySpan<byte> publicKey32, Span<byte> spkiDer44)
    {
        if (publicKey32.Length != Ed25519Verifier.PublicKeySize)
        {
            throw new ArgumentException($"Ed25519 public key must be exactly {Ed25519Verifier.PublicKeySize} bytes.", nameof(publicKey32));
        }

        if (spkiDer44.Length < SpkiDerSize)
        {
            throw new ArgumentException($"Destination buffer must be at least {SpkiDerSize} bytes.", nameof(spkiDer44));
        }

        Ed25519Verifier.Ed25519SpkiPrefix.CopyTo(spkiDer44);
        publicKey32.CopyTo(spkiDer44[Ed25519Verifier.Ed25519SpkiPrefix.Length..]);
    }

    /// <summary>Exports the Base64-encoded 44-byte SPKI DER public key for a 32-byte Ed25519 seed.</summary>
    /// <param name="seed32">The 32-byte private seed.</param>
    /// <returns>Base64-encoded RFC 8410 SubjectPublicKeyInfo DER bytes.</returns>
    public static string ExportSpkiBase64(ReadOnlySpan<byte> seed32)
    {
        Span<byte> pub = stackalloc byte[Ed25519Verifier.PublicKeySize];
        Span<byte> spki = stackalloc byte[SpkiDerSize];
        DerivePublicKey(seed32, pub);
        EncodeSpkiDer(pub, spki);
        return Convert.ToBase64String(spki);
    }

    /// <summary>Produces a deterministic RFC 8032 64-byte Ed25519 signature over <paramref name="message"/>.</summary>
    /// <param name="message">Message bytes to sign.</param>
    /// <param name="seed32">The 32-byte private seed.</param>
    /// <param name="signature64">Destination span receiving the 64-byte signature.</param>
    public static void SignRaw(ReadOnlySpan<byte> message, ReadOnlySpan<byte> seed32, Span<byte> signature64)
    {
        if (seed32.Length != SeedSize)
        {
            throw new ArgumentException($"Ed25519 seed must be exactly {SeedSize} bytes.", nameof(seed32));
        }

        if (signature64.Length < Ed25519Verifier.SignatureSize)
        {
            throw new ArgumentException($"Destination buffer must be at least {Ed25519Verifier.SignatureSize} bytes.", nameof(signature64));
        }

        Span<byte> h = stackalloc byte[64];
        Span<byte> clamped = stackalloc byte[SeedSize];
        Span<byte> pub = stackalloc byte[Ed25519Verifier.PublicKeySize];
        Span<byte> rDigest = stackalloc byte[64];
        Span<byte> kDigest = stackalloc byte[64];
        try
        {
            SHA512.HashData(seed32, h);
            h[..SeedSize].CopyTo(clamped);
            ClampScalar(clamped);
            var prefix = h[SeedSize..];

            var scalarA = new BigInteger(clamped, isUnsigned: true, isBigEndian: false);
            var pointA = Ed25519Verifier.ScalarMultiply(Ed25519Verifier.BasePointB, scalarA);
            if (!Ed25519Verifier.EncodePoint(pointA, pub))
            {
                throw new CryptographicException("Failed to encode Ed25519 public key point.");
            }

            using (var rHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
            {
                rHasher.AppendData(prefix);
                rHasher.AppendData(message);
                rHasher.GetHashAndReset(rDigest);
            }

            var scalarR = new BigInteger(rDigest, isUnsigned: true, isBigEndian: false) % Ed25519Verifier.GroupOrderL;
            var pointR = Ed25519Verifier.ScalarMultiply(Ed25519Verifier.BasePointB, scalarR);
            var rBytes = signature64[..Ed25519Verifier.PublicKeySize];
            if (!Ed25519Verifier.EncodePoint(pointR, rBytes))
            {
                throw new CryptographicException("Failed to encode Ed25519 nonce point.");
            }

            using (var kHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
            {
                kHasher.AppendData(rBytes);
                kHasher.AppendData(pub);
                kHasher.AppendData(message);
                kHasher.GetHashAndReset(kDigest);
            }

            var scalarK = new BigInteger(kDigest, isUnsigned: true, isBigEndian: false) % Ed25519Verifier.GroupOrderL;
            var scalarS = Ed25519Verifier.Mod(scalarR + (scalarK * scalarA), Ed25519Verifier.GroupOrderL);
            var sBytes = signature64.Slice(Ed25519Verifier.PublicKeySize, Ed25519Verifier.PublicKeySize);
            sBytes.Clear();
            if (!scalarS.TryWriteBytes(sBytes, out _, isUnsigned: true, isBigEndian: false))
            {
                throw new CryptographicException("Failed to encode Ed25519 signature scalar.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(h);
            CryptographicOperations.ZeroMemory(clamped);
            CryptographicOperations.ZeroMemory(rDigest);
            CryptographicOperations.ZeroMemory(kDigest);
        }
    }

    /// <summary>Produces a Base64-encoded 64-byte Ed25519 signature over <paramref name="message"/>.</summary>
    /// <param name="message">Message bytes to sign.</param>
    /// <param name="seed32">The 32-byte private seed.</param>
    /// <returns>Base64-encoded 64-byte Ed25519 signature.</returns>
    public static string SignBase64(ReadOnlySpan<byte> message, ReadOnlySpan<byte> seed32)
    {
        Span<byte> signature = stackalloc byte[Ed25519Verifier.SignatureSize];
        SignRaw(message, seed32, signature);
        return Convert.ToBase64String(signature);
    }

    private static void ClampScalar(Span<byte> scalar32)
    {
        scalar32[0] &= 248;
        scalar32[31] &= 127;
        scalar32[31] |= 64;
    }
}
