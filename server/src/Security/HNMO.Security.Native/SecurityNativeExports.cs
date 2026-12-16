// <copyright file="SecurityNativeExports.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Native;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Security.Core;

/// <summary>
/// NativeAOT C-ABI entrypoints exporting HNMO cryptographic verification and licensing checks.
/// </summary>
public static unsafe class SecurityNativeExports
{
    /// <summary>Gets the native C-ABI protocol version.</summary>
    /// <returns>The ABI version integer (<c>1</c>).</returns>
    [UnmanagedCallersOnly(EntryPoint = "hnmo_security_abi_version", CallConvs = [typeof(CallConvCdecl)])]
    public static int GetAbiVersion() => 1;

    /// <summary>Verifies a raw 64-byte Ed25519 signature against a 32-byte raw public key.</summary>
    /// <param name="messagePtr">Pointer to message bytes (may be null only when <paramref name="messageLen"/> is 0).</param>
    /// <param name="messageLen">Byte length of the message.</param>
    /// <param name="signaturePtr">Pointer to the 64-byte signature.</param>
    /// <param name="signatureLen">Byte length of the signature (must be 64).</param>
    /// <param name="publicKeyPtr">Pointer to the 32-byte raw Ed25519 public key.</param>
    /// <param name="publicKeyLen">Byte length of the public key (must be 32).</param>
    /// <returns><c>0</c> if valid, <c>1</c> if invalid signature, <c>-1</c> on invalid arguments.</returns>
    [UnmanagedCallersOnly(EntryPoint = "hnmo_verify_ed25519_raw", CallConvs = [typeof(CallConvCdecl)])]
    public static int VerifyEd25519Raw(
        byte* messagePtr,
        int messageLen,
        byte* signaturePtr,
        int signatureLen,
        byte* publicKeyPtr,
        int publicKeyLen)
    {
        if (!TryAsSpan(messagePtr, messageLen, allowEmpty: true, out var msg)
            || !TryAsSpan(signaturePtr, signatureLen, allowEmpty: false, out var sig)
            || !TryAsSpan(publicKeyPtr, publicKeyLen, allowEmpty: false, out var pub))
        {
            return -1;
        }

        if (sig.Length != Ed25519Verifier.SignatureSize || pub.Length != Ed25519Verifier.PublicKeySize)
        {
            return -1;
        }

        return Ed25519Verifier.VerifyRaw(msg, sig, pub) ? 0 : 1;
    }

    /// <summary>Verifies a raw 64-byte Ed25519 signature using a PEM-encoded SPKI public key.</summary>
    /// <param name="messagePtr">Pointer to message bytes.</param>
    /// <param name="messageLen">Byte length of the message.</param>
    /// <param name="signaturePtr">Pointer to the 64-byte signature.</param>
    /// <param name="signatureLen">Byte length of the signature.</param>
    /// <param name="pemPtr">Pointer to UTF-8 PEM public key bytes.</param>
    /// <param name="pemLen">Byte length of the PEM buffer.</param>
    /// <returns><c>0</c> if valid, <c>1</c> if invalid signature, <c>-1</c> on invalid arguments or malformed PEM.</returns>
    [UnmanagedCallersOnly(EntryPoint = "hnmo_verify_ed25519_pem", CallConvs = [typeof(CallConvCdecl)])]
    public static int VerifyEd25519Pem(
        byte* messagePtr,
        int messageLen,
        byte* signaturePtr,
        int signatureLen,
        byte* pemPtr,
        int pemLen)
    {
        if (!TryAsSpan(messagePtr, messageLen, allowEmpty: true, out var msg)
            || !TryAsSpan(signaturePtr, signatureLen, allowEmpty: false, out var sig)
            || !TryAsSpan(pemPtr, pemLen, allowEmpty: false, out var pem))
        {
            return -1;
        }

        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(pem, rawKey, out _) || sig.Length != Ed25519Verifier.SignatureSize)
        {
            return -1;
        }

        return Ed25519Verifier.VerifyRaw(msg, sig, rawKey) ? 0 : 1;
    }

    /// <summary>Verifies a domain-separated Ed25519 signature (<paramref name="domainPtr"/> + <paramref name="payloadPtr"/>) using a PEM public key.</summary>
    /// <param name="domainPtr">Pointer to domain prefix bytes.</param>
    /// <param name="domainLen">Byte length of domain prefix.</param>
    /// <param name="payloadPtr">Pointer to payload bytes.</param>
    /// <param name="payloadLen">Byte length of payload.</param>
    /// <param name="signaturePtr">Pointer to 64-byte signature.</param>
    /// <param name="signatureLen">Byte length of signature.</param>
    /// <param name="pemPtr">Pointer to UTF-8 PEM key bytes.</param>
    /// <param name="pemLen">Byte length of PEM bytes.</param>
    /// <returns><c>0</c> if valid, <c>1</c> if invalid signature, <c>-1</c> on invalid arguments.</returns>
    [UnmanagedCallersOnly(EntryPoint = "hnmo_verify_domain_ed25519_pem", CallConvs = [typeof(CallConvCdecl)])]
    public static int VerifyDomainEd25519Pem(
        byte* domainPtr,
        int domainLen,
        byte* payloadPtr,
        int payloadLen,
        byte* signaturePtr,
        int signatureLen,
        byte* pemPtr,
        int pemLen)
    {
        if (!TryAsSpan(domainPtr, domainLen, allowEmpty: true, out var domain)
            || !TryAsSpan(payloadPtr, payloadLen, allowEmpty: true, out var payload)
            || !TryAsSpan(signaturePtr, signatureLen, allowEmpty: false, out var sig)
            || !TryAsSpan(pemPtr, pemLen, allowEmpty: false, out var pem))
        {
            return -1;
        }

        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(pem, rawKey, out _) || sig.Length != Ed25519Verifier.SignatureSize)
        {
            return -1;
        }

        return Ed25519Verifier.VerifyDomainSeparatedRaw(domain, payload, sig, rawKey) ? 0 : 1;
    }

    /// <summary>Verifies the Ed25519 signature and JSON structure of an HNMO integrity manifest.</summary>
    /// <param name="manifestPtr">Pointer to manifest bytes.</param>
    /// <param name="manifestLen">Length of manifest bytes.</param>
    /// <param name="signaturePtr">Pointer to 64-byte signature.</param>
    /// <param name="signatureLen">Length of signature.</param>
    /// <param name="pemPtr">Pointer to SPKI PEM public key bytes.</param>
    /// <param name="pemLen">Length of PEM bytes.</param>
    /// <param name="domainSeparatedV1"><c>1</c> to require <c>HNMO-INTEGRITY-V1\n</c> prefix; <c>0</c> for raw manifest.</param>
    /// <param name="outEntryCount">Optional pointer receiving the parsed file count.</param>
    /// <returns><c>0</c> valid, <c>1</c> missing/unsigned, <c>2</c> signature invalid, <c>3</c> manifest invalid, <c>-1</c> bad key.</returns>
    [UnmanagedCallersOnly(EntryPoint = "hnmo_verify_manifest_v1", CallConvs = [typeof(CallConvCdecl)])]
    public static int VerifyManifestV1(
        byte* manifestPtr,
        int manifestLen,
        byte* signaturePtr,
        int signatureLen,
        byte* pemPtr,
        int pemLen,
        int domainSeparatedV1,
        int* outEntryCount)
    {
        if (outEntryCount != null)
        {
            *outEntryCount = 0;
        }

        if (!TryAsSpan(pemPtr, pemLen, allowEmpty: false, out var pem))
        {
            return -1;
        }

        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(pem, rawKey, out _))
        {
            return -1;
        }

        if (!TryAsSpan(manifestPtr, manifestLen, allowEmpty: true, out var manifest)
            || !TryAsSpan(signaturePtr, signatureLen, allowEmpty: true, out var sig)
            || manifest.IsEmpty
            || sig.IsEmpty)
        {
            return 1;
        }

        var sigOk = domainSeparatedV1 != 0
            ? Ed25519Verifier.VerifyDomainSeparatedRaw(SecurityManifestVerifier.IntegrityV1DomainPrefix, manifest, sig, rawKey)
            : Ed25519Verifier.VerifyRaw(manifest, sig, rawKey);

        if (!sigOk)
        {
            return 2;
        }

        if (!SecurityManifestVerifier.TryParseManifest(manifest, out _, out var entries) || entries.Count == 0)
        {
            return 3;
        }

        if (outEntryCount != null)
        {
            *outEntryCount = entries.Count;
        }

        return 0;
    }

    /// <summary>Verifies and parses a <c>license.hnmo</c> JSON buffer.</summary>
    /// <param name="licensePtr">Pointer to UTF-8 JSON bytes of <c>license.hnmo</c>.</param>
    /// <param name="licenseLen">Byte length of license.</param>
    /// <param name="pemPtr">Pointer to SPKI PEM key bytes.</param>
    /// <param name="pemLen">Byte length of PEM.</param>
    /// <param name="machineIdPtr">Pointer to UTF-8 machine id string.</param>
    /// <param name="machineIdLen">Byte length of machine id.</param>
    /// <param name="legacyMachineIdPtr">Optional pointer to UTF-8 legacy machine id.</param>
    /// <param name="legacyMachineIdLen">Byte length of legacy machine id.</param>
    /// <param name="seasonPtr">Optional pointer to UTF-8 season key.</param>
    /// <param name="seasonLen">Byte length of season key.</param>
    /// <param name="todayYyyyMmDd">Today's date encoded as integer <c>yyyyMMdd</c>.</param>
    /// <param name="outMaxPlayers">Receives resolved player limit.</param>
    /// <param name="outFolders">Receives resolved folder limit (1..50).</param>
    /// <param name="outExpiresYyyyMmDd">Receives expiration date as <c>yyyyMMdd</c> or <c>0</c> if perpetual.</param>
    /// <returns><c>0</c> valid, <c>1</c> missing/malformed, <c>2</c> invalid signature, <c>3</c> invalid players, <c>4</c> expired, <c>5</c> machine mismatch, <c>6</c> season mismatch, <c>-1</c> bad args.</returns>
    [UnmanagedCallersOnly(EntryPoint = "hnmo_validate_license_json", CallConvs = [typeof(CallConvCdecl)])]
    public static int ValidateLicenseJson(
        byte* licensePtr,
        int licenseLen,
        byte* pemPtr,
        int pemLen,
        byte* machineIdPtr,
        int machineIdLen,
        byte* legacyMachineIdPtr,
        int legacyMachineIdLen,
        byte* seasonPtr,
        int seasonLen,
        int todayYyyyMmDd,
        int* outMaxPlayers,
        int* outFolders,
        int* outExpiresYyyyMmDd)
    {
        if (outMaxPlayers != null)
        {
            *outMaxPlayers = SecurityLicenseParser.DefaultMaximumPlayers;
        }

        if (outFolders != null)
        {
            *outFolders = SecurityLicenseParser.DefaultFolders;
        }

        if (outExpiresYyyyMmDd != null)
        {
            *outExpiresYyyyMmDd = 0;
        }

        if (!TryAsSpan(pemPtr, pemLen, allowEmpty: false, out var pem)
            || !TryAsSpan(machineIdPtr, machineIdLen, allowEmpty: true, out var machineBytes)
            || !TryAsSpan(legacyMachineIdPtr, legacyMachineIdLen, allowEmpty: true, out var legacyBytes)
            || !TryAsSpan(seasonPtr, seasonLen, allowEmpty: true, out var seasonBytes)
            || !TryParseYyyyMmDd(todayYyyyMmDd, out var today))
        {
            return -1;
        }

        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        if (!Ed25519Verifier.TryParsePemPublicKey(pem, rawKey, out _))
        {
            return -1;
        }

        if (!TryAsSpan(licensePtr, licenseLen, allowEmpty: true, out var licenseSpan) || licenseSpan.IsEmpty)
        {
            return 1;
        }

        var machineId = machineBytes.IsEmpty ? string.Empty : Encoding.UTF8.GetString(machineBytes);
        var legacyId = legacyBytes.IsEmpty ? null : Encoding.UTF8.GetString(legacyBytes);
        var season = seasonBytes.IsEmpty ? null : Encoding.UTF8.GetString(seasonBytes);

        var result = SecurityLicenseParser.Verify(licenseSpan.ToArray(), pem.ToArray(), machineId, today, legacyId, season);
        if (outMaxPlayers != null)
        {
            *outMaxPlayers = result.MaximumPlayers;
        }

        if (outFolders != null)
        {
            *outFolders = result.Folders;
        }

        if (outExpiresYyyyMmDd != null && result.Expires is { } exp)
        {
            *outExpiresYyyyMmDd = (exp.Year * 10000) + (exp.Month * 100) + exp.Day;
        }

        return result.Status switch
        {
            LicenseValidationStatus.Valid => 0,
            LicenseValidationStatus.Missing or LicenseValidationStatus.Malformed => 1,
            LicenseValidationStatus.InvalidSignature => 2,
            LicenseValidationStatus.InvalidPlayerCount => 3,
            LicenseValidationStatus.Expired => 4,
            LicenseValidationStatus.MachineMismatch => 5,
            LicenseValidationStatus.SeasonMismatch => 6,
            _ => 1,
        };
    }

    /// <summary>Validates an HNMO build stamp string against an optional expected project UUID.</summary>
    /// <param name="stampPtr">Pointer to UTF-8 build stamp bytes.</param>
    /// <param name="stampLen">Byte length of stamp.</param>
    /// <param name="expectedProjectIdPtr">Optional pointer to UTF-8 expected project UUID.</param>
    /// <param name="expectedProjectIdLen">Byte length of expected project UUID (0 for default).</param>
    /// <returns><c>0</c> valid, <c>1</c> invalid format, <c>2</c> project UUID mismatch, <c>-1</c> bad arguments.</returns>
    [UnmanagedCallersOnly(EntryPoint = "hnmo_validate_build_stamp", CallConvs = [typeof(CallConvCdecl)])]
    public static int ValidateBuildStamp(
        byte* stampPtr,
        int stampLen,
        byte* expectedProjectIdPtr,
        int expectedProjectIdLen)
    {
        if (!TryAsSpan(stampPtr, stampLen, allowEmpty: true, out var stampBytes)
            || !TryAsSpan(expectedProjectIdPtr, expectedProjectIdLen, allowEmpty: true, out var expectedBytes))
        {
            return -1;
        }

        var stamp = stampBytes.IsEmpty ? null : Encoding.UTF8.GetString(stampBytes);
        var expectedProject = expectedBytes.IsEmpty ? null : Encoding.UTF8.GetString(expectedBytes);
        if (!BuildStampValidator.TryParse(stamp, out _, out _))
        {
            return 1;
        }

        return BuildStampValidator.IsValid(stamp, expectedProject) ? 0 : 2;
    }

    private static bool TryAsSpan(byte* ptr, int length, bool allowEmpty, out ReadOnlySpan<byte> span)
    {
        if (length < 0)
        {
            span = default;
            return false;
        }

        if (length == 0)
        {
            span = ReadOnlySpan<byte>.Empty;
            return allowEmpty;
        }

        if (ptr == null)
        {
            span = default;
            return false;
        }

        span = new ReadOnlySpan<byte>(ptr, length);
        return true;
    }

    private static bool TryParseYyyyMmDd(int value, out DateOnly date)
    {
        if (value is < 10101 or > 99991231)
        {
            date = default;
            return false;
        }

        return DateOnly.TryParseExact(
            value.ToString("00000000", CultureInfo.InvariantCulture),
            "yyyyMMdd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }
}
