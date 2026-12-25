// <copyright file="IntegrityVerifier.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Integrity;

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using HNMO.Security.Core;

/// <summary>
/// Verifies the HNMO build integrity manifest: a signed list of the key shipped files and
/// their SHA-256 hashes. The manifest is signed at package time with the private Ed25519 key
/// (which never ships); the public key ships (embedded in this assembly). At startup the server
/// re-hashes the files and checks the signature, so a tampered or rebranded folder is detected.
/// Routes cryptographic and manifest verification through <see cref="HNMO.Security.Core"/> (and
/// <c>HNMO.Security.Native</c> when present on the host OS).
/// </summary>
public static class IntegrityVerifier
{
    /// <summary>
    /// The file name of the integrity manifest written into the folder at package time.
    /// </summary>
    public const string ManifestFileName = SecurityManifestVerifier.ManifestFileName;

    /// <summary>
    /// The file name of the detached signature (base64) of the manifest.
    /// </summary>
    public const string SignatureFileName = SecurityManifestVerifier.SignatureFileName;

    private const string EmbeddedPublicKeyResourceSuffix = "integrity-pub.pem";
    private static readonly Lock BridgeSync = new();
    private static NativeSecurityBridge _securityBridge = CreateDefaultBridge();

    /// <summary>
    /// Gets a value indicating whether the assembly was compiled as a packaged distribution (<c>HnmoPackagedBuild=true</c>).
    /// </summary>
    public static bool IsPackagedBuild { get; } = ResolvePackagedBuildFlag();

    /// <summary>
    /// Gets a value indicating whether the NativeAOT <c>HNMO.Security.Native</c> binary is currently loaded
    /// instead of the pure managed <see cref="HNMO.Security.Core"/> fallback.
    /// </summary>
    public static bool IsNativeSecurityLoaded
    {
        get
        {
            lock (BridgeSync)
            {
                return _securityBridge.IsNativeLoaded;
            }
        }
    }

    /// <summary>
    /// Attempts to load the <c>HNMO.Security.Native</c> shared library from <paramref name="nativeLibraryPath"/>,
    /// falling back gracefully to pure managed <see cref="HNMO.Security.Core"/> when unavailable (e.g., cross-platform dev).
    /// </summary>
    /// <param name="nativeLibraryPath">Explicit path to native library, or <c>null</c> to reset to default probe.</param>
    /// <returns><c>true</c> if the native library loaded cleanly; otherwise <c>false</c>.</returns>
    public static bool TryUseNativeLibrary(string? nativeLibraryPath = null)
        => TryUseNativeLibrary(nativeLibraryPath, requireNative: false);

    /// <summary>
    /// Attempts to load the <c>HNMO.Security.Native</c> shared library from <paramref name="nativeLibraryPath"/>,
    /// throwing <see cref="DllNotFoundException"/> or <see cref="EntryPointNotFoundException"/> when <paramref name="requireNative"/> is <c>true</c> and loading fails.
    /// </summary>
    /// <param name="nativeLibraryPath">Explicit path to native library, or <c>null</c> to reset to default probe.</param>
    /// <param name="requireNative">Whether loading the native library is required.</param>
    /// <returns><c>true</c> if the native library loaded cleanly; otherwise <c>false</c>.</returns>
    public static bool TryUseNativeLibrary(string? nativeLibraryPath, bool requireNative)
    {
        var next = NativeSecurityBridge.Create(nativeLibraryPath, requireNative);
        NativeSecurityBridge? previous;
        lock (BridgeSync)
        {
            previous = _securityBridge;
            _securityBridge = next;
        }

        previous?.Dispose();
        return next.IsNativeLoaded;
    }

    /// <summary>
    /// Loads the Ed25519 public key (PEM) embedded in this assembly.
    /// </summary>
    /// <returns>The PEM bytes, or <c>null</c> if the resource is missing.</returns>
    public static byte[]? LoadEmbeddedPublicKeyPem() => LoadEmbeddedPem(EmbeddedPublicKeyResourceSuffix);

    /// <summary>
    /// Loads the HNMO developer hub's licence key (PEM), once its public half is embedded (licence-pub.pem): licences
    /// issued on the hub are signed with it; the build key above stays on the developer's computer.
    /// </summary>
    /// <returns>The PEM bytes, or <c>null</c> if it isn't embedded yet.</returns>
    public static byte[]? LoadEmbeddedLicenceKeyPem() => LoadEmbeddedPem("licence-pub.pem");

    /// <summary>
    /// Loads the dedicated HNMO Hub host-link signing public key (PEM, hub-link-pub.pem), kept separate from the
    /// update integrity, admin-auth, and licence keys. Returns <c>null</c> until the key is embedded at build time.
    /// </summary>
    /// <returns>The PEM bytes, or <c>null</c> if not embedded yet.</returns>
    public static byte[]? LoadEmbeddedHubLinkKeyPem() => LoadEmbeddedPem("hub-link-pub.pem");

    /// <summary>
    /// Loads the dedicated HNMO Hub admin-auth relay signing public key (PEM, admin-auth-pub.pem), kept separate
    /// from the host-link, update integrity, and licence keys. Returns <c>null</c> until embedded at build time.
    /// </summary>
    /// <returns>The PEM bytes, or <c>null</c> if not embedded yet.</returns>
    public static byte[]? LoadEmbeddedAdminAuthKeyPem() => LoadEmbeddedPem("admin-auth-pub.pem");

    /// <summary>Loads the optional release signing public key (PEM, release-pub.pem), if embedded.</summary>
    /// <returns>The PEM bytes, or <c>null</c> if not embedded.</returns>
    public static byte[]? LoadEmbeddedReleaseKeyPem() => LoadEmbeddedPem("release-pub.pem");

    /// <summary>Loads the optional HVR verification public key (PEM, hvr-pub.pem), if embedded.</summary>
    /// <returns>The PEM bytes, or <c>null</c> if not embedded.</returns>
    public static byte[]? LoadEmbeddedHvrKeyPem() => LoadEmbeddedPem("hvr-pub.pem");

    /// <summary>
    /// Checks whether a candidate Hub-link Ed25519 public key matches or shares its SPKI key identifier
    /// with any embedded non-host-link key (build integrity, release, HVR, licence, admin-auth, or legacy build key),
    /// enforcing strict "one key, one purpose" isolation.
    /// </summary>
    /// <param name="candidatePublicKeyPem">Candidate Ed25519 SPKI PEM bytes.</param>
    /// <returns><see langword="true"/> if the candidate collides with another key purpose or cannot be parsed.</returns>
    public static bool IsHubLinkKeyColliding(ReadOnlySpan<byte> candidatePublicKeyPem)
        => IsKeyCollidingWith(
            candidatePublicKeyPem,
            [
                LoadEmbeddedPublicKeyPem(),
                LoadEmbeddedLicenceKeyPem(),
                LoadEmbeddedLegacyBuildKeyPem(),
                LoadEmbeddedReleaseKeyPem(),
                LoadEmbeddedHvrKeyPem(),
                LoadEmbeddedAdminAuthKeyPem(),
            ]);

    /// <summary>
    /// Checks whether a candidate Hub admin-auth Ed25519 public key matches or shares its SPKI key identifier
    /// with any embedded non-admin-auth key (build integrity, release, HVR, licence, host-link, or legacy build key),
    /// enforcing strict "one key, one purpose" isolation.
    /// </summary>
    /// <param name="candidatePublicKeyPem">Candidate Ed25519 SPKI PEM bytes.</param>
    /// <returns><see langword="true"/> if the candidate collides with another key purpose or cannot be parsed.</returns>
    public static bool IsAdminAuthKeyColliding(ReadOnlySpan<byte> candidatePublicKeyPem)
        => IsKeyCollidingWith(
            candidatePublicKeyPem,
            [
                LoadEmbeddedPublicKeyPem(),
                LoadEmbeddedLicenceKeyPem(),
                LoadEmbeddedLegacyBuildKeyPem(),
                LoadEmbeddedReleaseKeyPem(),
                LoadEmbeddedHvrKeyPem(),
                LoadEmbeddedHubLinkKeyPem(),
            ]);

    private static bool IsKeyCollidingWith(ReadOnlySpan<byte> candidatePublicKeyPem, ReadOnlySpan<byte[]?> otherKeys)
    {
        Span<byte> candidateRaw = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(candidatePublicKeyPem, candidateRaw, out var candidateKeyId))
        {
            return true;
        }

        Span<byte> otherRaw = stackalloc byte[Ed25519Verifier.PublicKeySize];
        foreach (var otherPem in otherKeys)
        {
            if (otherPem is not { Length: > 0 })
            {
                continue;
            }

            if (!Ed25519Verifier.TryParsePemPublicKey(otherPem, otherRaw, out var otherKeyId))
            {
                continue;
            }

            if (candidateRaw.SequenceEqual(otherRaw)
                || string.Equals(candidateKeyId, otherKeyId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Loads the previous build key (PEM, legacy-build-pub.pem): licences only. It signed licences before 1.0.4; it never
    /// verifies the build or an update.
    /// </summary>
    /// <returns>The PEM bytes, or <c>null</c> if it isn't embedded.</returns>
    public static byte[]? LoadEmbeddedLegacyBuildKeyPem() => LoadEmbeddedPem("legacy-build-pub.pem");

    /// <summary>
    /// Verifies the build against a manifest and detached signature found in <paramref name="manifestDir"/>,
    /// re-hashing files relative to <paramref name="contentRoot"/>.
    /// </summary>
    /// <param name="manifestDir">The directory holding the manifest and signature files.</param>
    /// <param name="contentRoot">The base directory that manifest paths are relative to.</param>
    /// <param name="publicKeyPem">The Ed25519 public key in PEM form.</param>
    /// <returns>The verification result.</returns>
    public static IntegrityResult VerifyFolder(string manifestDir, string contentRoot, byte[] publicKeyPem)
    {
        var manifestPath = Path.Combine(manifestDir, ManifestFileName);
        var signaturePath = Path.Combine(manifestDir, SignatureFileName);
        byte[]? manifestBytes;
        byte[]? signatureText;
        try
        {
            manifestBytes = PackageCheck.ReadOrNull(manifestPath);
            signatureText = PackageCheck.ReadOrNull(signaturePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new IntegrityResult(IntegrityStatus.Ok, "HNMO integrity: the signed manifest is held by another program and couldn't be read.", [], UnreadableFiles: [ManifestFileName]);
        }

        byte[]? signature = null;
        if (signatureText is not null)
        {
            try
            {
                signature = Convert.FromBase64String(Encoding.UTF8.GetString(signatureText).Trim('\uFEFF', ' ', '\r', '\n', '\t'));
            }
            catch (FormatException)
            {
                if (manifestBytes is { Length: > 0 })
                {
                    return new IntegrityResult(IntegrityStatus.SignatureInvalid, "HNMO integrity: the manifest signature file is malformed — it cannot be decoded.", Array.Empty<string>());
                }

                signature = null;
            }

            if (signature is { Length: 0 } && manifestBytes is { Length: > 0 })
            {
                return new IntegrityResult(IntegrityStatus.SignatureInvalid, "HNMO integrity: the manifest signature file is empty — it was altered.", Array.Empty<string>());
            }
        }

        var unreadable = new List<string>();
        var result = VerifyHashes(
            manifestBytes,
            signature,
            publicKeyPem,
            relativePath => PackageCheck.HashOrNull(Path.GetFullPath(Path.Combine(contentRoot, relativePath))),
            IntegritySignatureMode.RawManifest,
            unreadable);
        return unreadable.Count > 0 ? result with { UnreadableFiles = unreadable } : result;
    }

    /// <summary>
    /// Verifies a manifest and signature against the public key, re-hashing each listed file
    /// through <paramref name="readFile"/>. Pure and side-effect free, so it is unit-testable
    /// with in-memory inputs.
    /// </summary>
    /// <param name="manifestBytes">The exact manifest bytes that were signed, or <c>null</c> if absent.</param>
    /// <param name="signature">The raw Ed25519 signature over the manifest bytes, or <c>null</c> if absent.</param>
    /// <param name="publicKeyPem">The Ed25519 public key in PEM form.</param>
    /// <param name="readFile">Returns the bytes of a listed file by its manifest path, or <c>null</c> if missing.</param>
    /// <returns>The verification result.</returns>
    public static IntegrityResult Verify(byte[]? manifestBytes, byte[]? signature, byte[] publicKeyPem, Func<string, byte[]?> readFile)
        => Verify(manifestBytes, signature, publicKeyPem, readFile, IntegritySignatureMode.RawManifest);

    /// <summary>
    /// Verifies a manifest and signature using either raw manifest bytes or the <c>HNMO-INTEGRITY-V1</c> domain prefix.
    /// </summary>
    /// <param name="manifestBytes">The manifest bytes, or <c>null</c> if absent.</param>
    /// <param name="signature">The raw Ed25519 signature, or <c>null</c> if absent.</param>
    /// <param name="publicKeyPem">The Ed25519 public key in PEM form.</param>
    /// <param name="readFile">Returns the bytes of a listed file by its manifest path, or <c>null</c> if missing.</param>
    /// <param name="mode">The signature domain mode.</param>
    /// <returns>The verification result.</returns>
    public static IntegrityResult Verify(
        byte[]? manifestBytes,
        byte[]? signature,
        byte[] publicKeyPem,
        Func<string, byte[]?> readFile,
        IntegritySignatureMode mode)
        => VerifyHashes(manifestBytes, signature, publicKeyPem, path => readFile(path) is { } bytes ? SHA256.HashData(bytes) : null, mode, unreadableFiles: null);

    private static IntegrityResult VerifyHashes(
        byte[]? manifestBytes,
        byte[]? signature,
        byte[] publicKeyPem,
        Func<string, byte[]?> hashFile,
        IntegritySignatureMode mode,
        ICollection<string>? unreadableFiles)
    {
        if (manifestBytes is null || manifestBytes.Length == 0 || signature is null || signature.Length == 0)
        {
            return new IntegrityResult(IntegrityStatus.Unsigned, "HNMO integrity: no signed manifest found (unsigned/development build).", Array.Empty<string>());
        }

        // First validate signature and manifest structure via NativeSecurityBridge (invokes C-ABI when native DLL is present).
        var bridgeStatus = GetSecurityBridge().VerifyManifestSignatureAndStructure(manifestBytes, signature, publicKeyPem, mode, out _);
        if (bridgeStatus == SecurityIntegrityStatus.SignatureInvalid)
        {
            return new IntegrityResult(IntegrityStatus.SignatureInvalid, "HNMO integrity: the manifest signature is INVALID — the manifest or signature was altered.", Array.Empty<string>());
        }

        if (bridgeStatus == SecurityIntegrityStatus.ManifestInvalid)
        {
            if (!SecurityManifestVerifier.TryParseManifest(manifestBytes, out _, out var parsed) || parsed.Count > 0)
            {
                return new IntegrityResult(IntegrityStatus.ManifestInvalid, "HNMO integrity: the manifest could not be parsed.", Array.Empty<string>());
            }

            return new IntegrityResult(IntegrityStatus.ManifestInvalid, "HNMO integrity: the signed manifest lists no files.", Array.Empty<string>());
        }

        var coreResult = SecurityManifestVerifier.VerifyHashes(manifestBytes, signature, publicKeyPem, hashFile, mode, unreadableFiles: unreadableFiles);
        return new IntegrityResult(
            MapStatus(coreResult.Status),
            coreResult.Message,
            coreResult.MismatchedFiles,
            coreResult.MismatchedCreditFiles);
    }

    /// <summary>Verifies an Ed25519 signature over a message with a public key (PEM).</summary>
    /// <param name="message">The signed bytes.</param>
    /// <param name="signature">The raw signature.</param>
    /// <param name="publicKeyPem">The public key in PEM form.</param>
    /// <returns><c>true</c> for a valid signature.</returns>
    public static bool VerifySignature(byte[] message, byte[] signature, byte[] publicKeyPem)
        => Ed25519Verifier.VerifyPem(message, signature, publicKeyPem)
           && GetSecurityBridge().VerifyEd25519Pem(message, signature, publicKeyPem);

    /// <summary>Gets the active security verification bridge (native C-ABI when loaded, otherwise managed core).</summary>
    /// <returns>The active <see cref="NativeSecurityBridge"/> instance.</returns>
    internal static NativeSecurityBridge GetSecurityBridge()
    {
        lock (BridgeSync)
        {
            return _securityBridge;
        }
    }

    /// <summary>
    /// Looks for the native library again, after it was missing at the start. The bridge in use isn't ended: another thread may
    /// be asking it right now.
    /// </summary>
    /// <returns>Whether the library of this release is there now.</returns>
    internal static bool TryFindNativeLibraryAgain()
    {
        var next = CreateDefaultBridge();
        if (!next.HasEntitlementRules)
        {
            return false;
        }

        lock (BridgeSync)
        {
            _securityBridge = next;
        }

        return true;
    }

    private static NativeSecurityBridge CreateDefaultBridge()
        => NativeSecurityBridge.Create(null, requireNative: false);

    private static bool ResolvePackagedBuildFlag()
    {
        foreach (var attr in typeof(IntegrityVerifier).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attr.Key, "HNMO.PackagedBuild", StringComparison.Ordinal))
            {
                return string.Equals(attr.Value, "true", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(attr.Value, "1", StringComparison.Ordinal);
            }
        }

        return false;
    }

    private static IntegrityStatus MapStatus(SecurityIntegrityStatus status) => status switch
    {
        SecurityIntegrityStatus.Ok => IntegrityStatus.Ok,
        SecurityIntegrityStatus.Unsigned => IntegrityStatus.Unsigned,
        SecurityIntegrityStatus.SignatureInvalid => IntegrityStatus.SignatureInvalid,
        SecurityIntegrityStatus.ManifestInvalid => IntegrityStatus.ManifestInvalid,
        _ => IntegrityStatus.FileMismatch,
    };

    private static byte[]? LoadEmbeddedPem(string suffix)
    {
        var assembly = typeof(IntegrityVerifier).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            return null;
        }

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
