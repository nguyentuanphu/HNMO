// <copyright file="NativeSecurityBridge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Runtime.InteropServices;

/// <summary>
/// Clean managed wrapper over the optional <c>HNMO.Security.Native</c> NativeAOT C-ABI shared library,
/// falling back cleanly to the pure managed <see cref="HNMO.Security.Core"/> implementation when the native binary is absent.
/// </summary>
public sealed unsafe class NativeSecurityBridge : IDisposable
{
    /// <summary>Base shared library name imported by P/Invoke.</summary>
    public const string NativeLibraryName = "HNMO.Security.Native";

    private nint _libraryHandle;
    private bool _disposed;

    private NativeSecurityBridge(nint libraryHandle)
    {
        this._libraryHandle = libraryHandle;
    }

    /// <summary>Gets a value indicating whether the NativeAOT shared library is currently loaded.</summary>
    public bool IsNativeLoaded => !this._disposed && this._libraryHandle != 0;

    /// <summary>
    /// Creates a bridge that loads <c>HNMO.Security.Native</c> from <paramref name="nativeLibraryPath"/> if provided and loadable,
    /// otherwise operates in pure managed <see cref="HNMO.Security.Core"/> mode.
    /// </summary>
    /// <param name="nativeLibraryPath">Optional explicit path to the compiled native shared library.</param>
    /// <returns>An initialized <see cref="NativeSecurityBridge"/>.</returns>
    public static NativeSecurityBridge Create(string? nativeLibraryPath = null)
    {
        nint handle = 0;
        if (!string.IsNullOrWhiteSpace(nativeLibraryPath)
            && NativeLibrary.TryLoad(nativeLibraryPath, out var loaded))
        {
            handle = loaded;
        }
        else if (NativeLibrary.TryLoad(NativeLibraryName, typeof(NativeSecurityBridge).Assembly, DllImportSearchPath.ApplicationDirectory, out var adjacent))
        {
            handle = adjacent;
        }

        return new NativeSecurityBridge(handle);
    }

    /// <summary>Queries the C-ABI version exported by the native library, or <c>1</c> in managed fallback mode.</summary>
    /// <returns>The ABI version integer.</returns>
    public int GetAbiVersion()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (this._libraryHandle != 0
            && NativeLibrary.TryGetExport(this._libraryHandle, "hnmo_security_abi_version", out var fnPtr))
        {
            var fn = (delegate* unmanaged[Cdecl]<int>)fnPtr;
            return fn();
        }

        return 1;
    }

    /// <summary>Verifies an Ed25519 signature over <paramref name="message"/> using a PEM public key.</summary>
    /// <param name="message">The signed bytes.</param>
    /// <param name="signature">The 64-byte raw signature.</param>
    /// <param name="publicKeyPem">The Ed25519 SPKI PEM key.</param>
    /// <returns><see langword="true"/> if valid.</returns>
    public bool VerifyEd25519Pem(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKeyPem)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (!Ed25519Verifier.VerifyPem(message, signature, publicKeyPem))
        {
            return false;
        }

        if (this._libraryHandle != 0
            && NativeLibrary.TryGetExport(this._libraryHandle, "hnmo_verify_ed25519_pem", out var fnPtr))
        {
            var fn = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int, byte*, int, int>)fnPtr;
            fixed (byte* msgPtr = message)
            {
                fixed (byte* sigPtr = signature)
                {
                    fixed (byte* pemPtr = publicKeyPem)
                    {
                        return fn(msgPtr, message.Length, sigPtr, signature.Length, pemPtr, publicKeyPem.Length) == 0;
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Verifies a signed integrity manifest header/entries using the native C-ABI export when loaded,
    /// returning status <c>0</c> on signature+manifest validity along with parsed entry count.
    /// </summary>
    /// <param name="manifestBytes">Raw JSON manifest bytes.</param>
    /// <param name="signature">Raw 64-byte signature.</param>
    /// <param name="publicKeyPem">PEM public key.</param>
    /// <param name="mode">Manifest domain separation mode.</param>
    /// <param name="entryCount">Outputs the number of listed files when parsed.</param>
    /// <returns><see cref="SecurityIntegrityStatus"/> reflecting signature and manifest parsing outcome.</returns>
    public SecurityIntegrityStatus VerifyManifestSignatureAndStructure(
        ReadOnlySpan<byte> manifestBytes,
        ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> publicKeyPem,
        IntegritySignatureMode mode,
        out int entryCount)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        entryCount = 0;

        if (this._libraryHandle != 0
            && NativeLibrary.TryGetExport(this._libraryHandle, "hnmo_verify_manifest_v1", out var fnPtr))
        {
            var fn = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int, byte*, int, int, int*, int>)fnPtr;
            int localCount = 0;
            int code;
            fixed (byte* manPtr = manifestBytes)
            {
                fixed (byte* sigPtr = signature)
                {
                    fixed (byte* pemPtr = publicKeyPem)
                    {
                        code = fn(manPtr, manifestBytes.Length, sigPtr, signature.Length, pemPtr, publicKeyPem.Length, (int)mode, &localCount);
                    }
                }
            }

            entryCount = localCount;
            return code switch
            {
                0 => SecurityIntegrityStatus.Ok,
                1 => SecurityIntegrityStatus.Unsigned,
                2 => SecurityIntegrityStatus.SignatureInvalid,
                _ => SecurityIntegrityStatus.ManifestInvalid,
            };
        }

        if (manifestBytes.IsEmpty || signature.IsEmpty)
        {
            return SecurityIntegrityStatus.Unsigned;
        }

        var sigOk = mode == IntegritySignatureMode.DomainSeparatedV1
            ? Ed25519Verifier.VerifyDomainSeparatedPem(SecurityManifestVerifier.IntegrityV1DomainPrefix, manifestBytes, signature, publicKeyPem)
            : Ed25519Verifier.VerifyPem(manifestBytes, signature, publicKeyPem);

        if (!sigOk)
        {
            return SecurityIntegrityStatus.SignatureInvalid;
        }

        if (!SecurityManifestVerifier.TryParseManifest(manifestBytes, out _, out var entries) || entries.Count == 0)
        {
            return SecurityIntegrityStatus.ManifestInvalid;
        }

        entryCount = entries.Count;
        return SecurityIntegrityStatus.Ok;
    }

    /// <summary>Validates a build stamp string via the native library when loaded or the managed validator.</summary>
    /// <param name="buildStamp">Candidate build stamp.</param>
    /// <param name="expectedProjectId">Expected UUID (null for default).</param>
    /// <returns><see langword="true"/> if valid.</returns>
    public bool ValidateBuildStamp(string? buildStamp, string? expectedProjectId = null)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (!BuildStampValidator.IsValid(buildStamp, expectedProjectId))
        {
            return false;
        }

        if (this._libraryHandle != 0
            && NativeLibrary.TryGetExport(this._libraryHandle, "hnmo_validate_build_stamp", out var fnPtr))
        {
            var stampBytes = string.IsNullOrEmpty(buildStamp) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(buildStamp);
            var projectBytes = string.IsNullOrEmpty(expectedProjectId) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(expectedProjectId);
            var fn = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int, int>)fnPtr;
            fixed (byte* sPtr = stampBytes)
            {
                fixed (byte* pPtr = projectBytes)
                {
                    return fn(sPtr, stampBytes.Length, pPtr, projectBytes.Length) == 0;
                }
            }
        }

        return true;
    }

    /// <summary>Verifies and parses a <c>license.hnmo</c> buffer using the native C-ABI export when loaded or the managed parser otherwise.</summary>
    /// <param name="licenseBytes">Raw <c>license.hnmo</c> JSON bytes.</param>
    /// <param name="publicKeyPem">Ed25519 SPKI PEM public key bytes.</param>
    /// <param name="machineId">Current machine id.</param>
    /// <param name="today">Current UTC date.</param>
    /// <param name="legacyMachineId">Optional legacy machine id.</param>
    /// <param name="season">Optional season key.</param>
    /// <returns>Structured validation outcome.</returns>
    public LicenseValidationResult ValidateLicense(
        byte[]? licenseBytes,
        byte[] publicKeyPem,
        string machineId,
        DateOnly today,
        string? legacyMachineId = null,
        string? season = null)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (this._libraryHandle != 0
            && NativeLibrary.TryGetExport(this._libraryHandle, "hnmo_validate_license_json", out var fnPtr))
        {
            var licSpan = licenseBytes ?? Array.Empty<byte>();
            var machineBytes = string.IsNullOrEmpty(machineId) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(machineId);
            var legacyBytes = string.IsNullOrEmpty(legacyMachineId) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(legacyMachineId);
            var seasonBytes = string.IsNullOrEmpty(season) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(season);
            var todayInt = (today.Year * 10000) + (today.Month * 100) + today.Day;

            int maxPlayers = SecurityLicenseParser.DefaultMaximumPlayers;
            int folders = SecurityLicenseParser.DefaultFolders;
            int expiresInt = 0;

            var fn = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int, byte*, int, byte*, int, byte*, int, int, int*, int*, int*, int>)fnPtr;
            int statusCode;
            fixed (byte* licPtr = licSpan)
            {
                fixed (byte* pemPtr = publicKeyPem)
                {
                    fixed (byte* macPtr = machineBytes)
                    {
                        fixed (byte* legPtr = legacyBytes)
                        {
                            fixed (byte* seaPtr = seasonBytes)
                            {
                                statusCode = fn(
                                    licPtr,
                                    licSpan.Length,
                                    pemPtr,
                                    publicKeyPem.Length,
                                    macPtr,
                                    machineBytes.Length,
                                    legPtr,
                                    legacyBytes.Length,
                                    seaPtr,
                                    seasonBytes.Length,
                                    todayInt,
                                    &maxPlayers,
                                    &folders,
                                    &expiresInt);
                            }
                        }
                    }
                }
            }

            DateOnly? expires = expiresInt > 0
                ? new DateOnly(expiresInt / 10000, (expiresInt / 100) % 100, expiresInt % 100)
                : null;
            var status = statusCode switch
            {
                0 => LicenseValidationStatus.Valid,
                2 => LicenseValidationStatus.InvalidSignature,
                3 => LicenseValidationStatus.InvalidPlayerCount,
                4 => LicenseValidationStatus.Expired,
                5 => LicenseValidationStatus.MachineMismatch,
                6 => LicenseValidationStatus.SeasonMismatch,
                _ => licenseBytes is null ? LicenseValidationStatus.Missing : LicenseValidationStatus.Malformed,
            };

            return new LicenseValidationResult(
                status,
                status == LicenseValidationStatus.Valid,
                maxPlayers,
                null,
                expires,
                $"Native security check status: {status}",
                null,
                folders);
        }

        return SecurityLicenseParser.Verify(licenseBytes, publicKeyPem, machineId, today, legacyMachineId, season);
    }

    /// <summary>Releases the native shared library handle, if one was loaded.</summary>
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        if (this._libraryHandle != 0)
        {
            NativeLibrary.Free(this._libraryHandle);
            this._libraryHandle = 0;
        }
    }
}
