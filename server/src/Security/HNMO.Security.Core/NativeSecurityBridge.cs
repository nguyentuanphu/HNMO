// <copyright file="NativeSecurityBridge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.IO;
using System.Runtime.InteropServices;

/// <summary>
/// Clean managed wrapper over the optional <c>HNMO.Security.Native</c> NativeAOT C-ABI shared library,
/// falling back cleanly to the pure managed <see cref="HNMO.Security.Core"/> implementation when the native binary is absent
/// (unless native mode is explicitly required).
/// </summary>
public sealed unsafe class NativeSecurityBridge : IDisposable
{
    /// <summary>Base shared library name imported by P/Invoke.</summary>
    public const string NativeLibraryName = "HNMO.Security.Native";

    /// <summary>The version of the native interface in 1.0.8: a library of it can still be used, but doesn't work out the limits.</summary>
    private const int FirstAbiVersion = 1;

    /// <summary>The version of the native interface which works out the limits itself.</summary>
    internal const int EntitlementAbiVersion = 2;

    /// <summary>The library couldn't read the question.</summary>
    internal const int Unreadable = -1;

    /// <summary>The answer is longer than the room given for it.</summary>
    internal const int TooLittleRoom = -2;

    /// <summary>A file was held by another program, or something else failed: ask again later.</summary>
    internal const int Busy = -3;

    private static readonly string[] RequiredExports =
    [
        "hnmo_security_abi_version",
        "hnmo_verify_ed25519_pem",
        "hnmo_verify_manifest_v1",
        "hnmo_validate_build_stamp",
        "hnmo_validate_license_json",
    ];

    private static readonly string[] EntitlementExports =
    [
        "hnmo_package_check_v2",
        "hnmo_entitlement_v2",
        "hnmo_admit_v2",
        "hnmo_verify_document_v2",
    ];

    private readonly bool _requireNative;
    private nint _libraryHandle;
    private bool _disposed;

    private NativeSecurityBridge(nint libraryHandle, bool requireNative)
    {
        this._libraryHandle = libraryHandle;
        this._requireNative = requireNative;
        this.HasEntitlementRules = libraryHandle != 0
            && Array.TrueForAll(EntitlementExports, name => NativeLibrary.TryGetExport(libraryHandle, name, out _))
            && this.GetAbiVersion() == EntitlementAbiVersion;
    }

    /// <summary>Gets a value indicating whether the NativeAOT shared library is currently loaded.</summary>
    public bool IsNativeLoaded => !this._disposed && this._libraryHandle != 0;

    /// <summary>
    /// Gets a value indicating whether the loaded library works out the limits itself. One of an earlier release doesn't: it was
    /// left over in the folder and isn't the one this release brought.
    /// </summary>
    public bool HasEntitlementRules { get; }

    /// <summary>Gets a value indicating whether native library loading is strictly required without managed fallback.</summary>
    public bool IsNativeRequired => this._requireNative;

    /// <summary>
    /// Creates a bridge that loads <c>HNMO.Security.Native</c> from <paramref name="nativeLibraryPath"/> if provided and loadable,
    /// otherwise operates in pure managed <see cref="HNMO.Security.Core"/> mode.
    /// </summary>
    /// <param name="nativeLibraryPath">Optional explicit path to the compiled native shared library.</param>
    /// <returns>An initialized <see cref="NativeSecurityBridge"/>.</returns>
    public static NativeSecurityBridge Create(string? nativeLibraryPath = null)
        => Create(nativeLibraryPath, requireNative: false);

    /// <summary>
    /// Creates a bridge that loads <c>HNMO.Security.Native</c> from <paramref name="nativeLibraryPath"/> (or standard probe paths when null),
    /// failing closed with <see cref="DllNotFoundException"/> or <see cref="EntryPointNotFoundException"/> when <paramref name="requireNative"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="nativeLibraryPath">Optional explicit path to the compiled native shared library.</param>
    /// <param name="requireNative">Whether loading the native shared library and its required C-ABI exports is mandatory.</param>
    /// <returns>An initialized <see cref="NativeSecurityBridge"/>.</returns>
    public static NativeSecurityBridge Create(string? nativeLibraryPath, bool requireNative)
    {
        nint handle = 0;
        var sawInvalidCandidate = false;
        if (!string.IsNullOrWhiteSpace(nativeLibraryPath))
        {
            if (NativeLibrary.TryLoad(nativeLibraryPath, out var loaded))
            {
                handle = AcceptOrFree(loaded, ref sawInvalidCandidate);
            }
        }
        else
        {
            // By its full path only. Without one, the system's folders are searched too, and a program published as a single
            // file doesn't look in its own folder at all.
            handle = ProbeLibraryWithRequiredExports(
                GetDefaultCandidatePaths(),
                File.Exists,
                static path => NativeLibrary.TryLoad(path, out var loaded) ? loaded : 0,
                NativeLibrary.Free,
                HasRequiredExports,
                out sawInvalidCandidate);
        }

        if (handle != 0 && !StartRuntime(handle))
        {
            // Not used, but not released either: its runtime has started (see Dispose).
            handle = 0;
            sawInvalidCandidate = true;
        }

        if (requireNative && handle == 0)
        {
            if (sawInvalidCandidate)
            {
                throw new EntryPointNotFoundException(
                    string.IsNullOrWhiteSpace(nativeLibraryPath)
                        ? $"Native security library '{NativeLibraryName}' was found, but no candidate provided all required C-ABI exports of version {EntitlementAbiVersion}."
                        : $"Native security library '{NativeLibraryName}' loaded from '{nativeLibraryPath}' did not provide all required C-ABI exports of version {EntitlementAbiVersion}.");
            }

            throw new DllNotFoundException(
                string.IsNullOrWhiteSpace(nativeLibraryPath)
                    ? $"Required native security library '{NativeLibraryName}' could not be loaded."
                    : $"Required native security library '{NativeLibraryName}' could not be loaded from '{nativeLibraryPath}'.");
        }

        return new NativeSecurityBridge(handle, requireNative);
    }

    /// <summary>
    /// Probes candidate native library paths in order, releasing and skipping any loaded library
    /// that does not export every required C-ABI entry point so stale libraries earlier in the probe
    /// order fall through to newer candidates.
    /// </summary>
    /// <param name="candidates">Ordered candidate file paths.</param>
    /// <param name="exists">Predicate checking whether a candidate exists.</param>
    /// <param name="tryLoad">Delegate attempting to load a candidate and returning a handle or <c>0</c>.</param>
    /// <param name="free">Delegate releasing a rejected library handle.</param>
    /// <param name="hasRequiredExports">Predicate validating all required C-ABI exports.</param>
    /// <param name="sawInvalidCandidate">Outputs <see langword="true"/> if at least one candidate loaded without required exports.</param>
    /// <returns>The first valid loaded handle, or <c>0</c> if none satisfied all required exports.</returns>
    public static nint ProbeLibraryWithRequiredExports(
        IEnumerable<string> candidates,
        Func<string, bool> exists,
        Func<string, nint> tryLoad,
        Action<nint> free,
        Func<nint, bool> hasRequiredExports,
        out bool sawInvalidCandidate)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(exists);
        ArgumentNullException.ThrowIfNull(tryLoad);
        ArgumentNullException.ThrowIfNull(free);
        ArgumentNullException.ThrowIfNull(hasRequiredExports);

        sawInvalidCandidate = false;
        foreach (var candidate in candidates)
        {
            if (!exists(candidate))
            {
                continue;
            }

            var candidateHandle = tryLoad(candidate);
            if (candidateHandle == 0)
            {
                continue;
            }

            var accepted = false;
            try
            {
                accepted = hasRequiredExports(candidateHandle);
            }
            finally
            {
                if (!accepted)
                {
                    free(candidateHandle);
                }
            }

            if (accepted)
            {
                return candidateHandle;
            }

            sawInvalidCandidate = true;
        }

        return 0;
    }

    private static nint AcceptOrFree(nint loaded, ref bool sawInvalidCandidate)
    {
        var accepted = false;
        try
        {
            accepted = HasRequiredExports(loaded);
        }
        finally
        {
            if (!accepted)
            {
                // Nothing of it has been called yet, so it can still be unloaded.
                NativeLibrary.Free(loaded);
            }
        }

        if (accepted)
        {
            return loaded;
        }

        sawInvalidCandidate = true;
        return 0;
    }

    /// <summary>Queries the C-ABI version exported by the native library, or <c>1</c> in managed fallback mode.</summary>
    /// <returns>The ABI version integer.</returns>
    public int GetAbiVersion()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (this.TryGetRequiredExport("hnmo_security_abi_version", out var fnPtr))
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

        if (this.TryGetRequiredExport("hnmo_verify_ed25519_pem", out var fnPtr))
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

        if (this.TryGetRequiredExport("hnmo_verify_manifest_v1", out var fnPtr))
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

        if (this.TryGetRequiredExport("hnmo_validate_build_stamp", out var fnPtr))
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
        if (this.TryGetRequiredExport("hnmo_validate_license_json", out var fnPtr))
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

    /// <summary>
    /// Works out the limits of this server: in the native library when it is there, else with the same rules in this program.
    /// </summary>
    /// <param name="query">What is known.</param>
    /// <param name="listFolder">The folder of the signed list of program files; <c>null</c>: <see cref="EntitlementQuery.Package"/> counts.</param>
    /// <param name="contentRoot">The folder the paths in the list start from.</param>
    /// <returns>The limits and the reason; <c>null</c> when it can't be decided now (a file is held by another program): ask again later.</returns>
    public EntitlementAnswer? Evaluate(EntitlementQuery query, string? listFolder = null, string? contentRoot = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ObjectDisposedException.ThrowIf(this._disposed, this);
        return this.HasEntitlementRules
            ? this.Ask("hnmo_entitlement_v2", EntitlementWire.WriteQuery(query, listFolder, contentRoot), out _)
            : InThisProgram(query, listFolder, contentRoot);
    }

    /// <summary>Decides whether one more player may enter.</summary>
    /// <param name="query">What is known.</param>
    /// <param name="othersInGame">The players who are in the game already.</param>
    /// <returns>Whether there is a place, and the limits; <c>null</c> when it can't be decided now.</returns>
    public (bool IsAdmitted, EntitlementAnswer Limits)? Admit(EntitlementQuery query, int othersInGame)
    {
        ArgumentNullException.ThrowIfNull(query);
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (!this.HasEntitlementRules)
        {
            return EntitlementRules.Admit(query, othersInGame);
        }

        return this.Ask("hnmo_admit_v2", EntitlementWire.WriteQuery(query, othersInGame: othersInGame), out var admitted) is { } limits
            ? (admitted, limits)
            : null;
    }

    /// <summary>Checks the program files of a folder with the key built into the library or, without it, into this program.</summary>
    /// <param name="listFolder">The folder of the signed list of files.</param>
    /// <param name="contentRoot">The folder the paths in the list start from.</param>
    /// <returns>The result; <c>null</c> when it can't be decided now (a file is held by another program): ask again later.</returns>
    public SecurityIntegrityStatus? CheckPackage(string listFolder, string contentRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(listFolder);
        ArgumentException.ThrowIfNullOrEmpty(contentRoot);
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (!this.HasEntitlementRules)
        {
            return InThisProgram(listFolder, contentRoot);
        }

        if (!NativeLibrary.TryGetExport(this._libraryHandle, "hnmo_package_check_v2", out var function))
        {
            return null;
        }

        var text = EntitlementWire.WriteFolders(listFolder, contentRoot);
        fixed (byte* textPtr = text)
        {
            var result = ((delegate* unmanaged[Cdecl]<byte*, int, int>)function)(textPtr, text.Length);
            return result >= 0 && Enum.IsDefined((SecurityIntegrityStatus)result) ? (SecurityIntegrityStatus)result : null;
        }
    }

    /// <summary>Checks the hub's signed list of withdrawn licences.</summary>
    /// <param name="document">The signed document.</param>
    /// <returns>Its payload; <c>null</c> when it isn't genuine.</returns>
    public byte[]? OpenWithdrawalList(ReadOnlySpan<byte> document) => this.OpenDocument(1, document);

    /// <summary>Checks the hub's signed note about a download.</summary>
    /// <param name="document">The signed document.</param>
    /// <returns>Its payload; <c>null</c> when it isn't genuine.</returns>
    public byte[]? OpenDownloadNote(ReadOnlySpan<byte> document) => this.OpenDocument(2, document);

    private static EntitlementAnswer? InThisProgram(EntitlementQuery query, string? listFolder, string? contentRoot)
    {
        if (listFolder is null || contentRoot is null)
        {
            return EntitlementRules.Evaluate(query);
        }

        return InThisProgram(listFolder, contentRoot) is { } package ? EntitlementRules.Evaluate(query with { Package = package }) : null;
    }

    private static SecurityIntegrityStatus? InThisProgram(string listFolder, string contentRoot)
    {
        try
        {
            return PackageCheck.Check(listFolder, contentRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private byte[]? OpenDocument(int kind, ReadOnlySpan<byte> document)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (!this.HasEntitlementRules || !NativeLibrary.TryGetExport(this._libraryHandle, "hnmo_verify_document_v2", out var function))
        {
            return SignedHubDocument.Open(document, kind == 1 ? SignedHubDocument.WithdrawnLicences : SignedHubDocument.DownloadNote, SecurityKeys.Documents);
        }

        // The payload is shorter than the document which carries it as base64.
        var payload = new byte[Math.Max(1, document.Length)];
        int length;
        fixed (byte* documentPtr = document)
        {
            fixed (byte* payloadPtr = payload)
            {
                if (((delegate* unmanaged[Cdecl]<int, byte*, int, byte*, int, int*, int>)function)(kind, documentPtr, document.Length, payloadPtr, payload.Length, &length) != 0)
                {
                    return null;
                }
            }
        }

        return payload[..length];
    }

    private EntitlementAnswer? Ask(string export, byte[] question, out bool isAdmitted)
    {
        isAdmitted = false;
        if (!NativeLibrary.TryGetExport(this._libraryHandle, export, out var function))
        {
            return null;
        }

        var answer = new byte[512];
        int length;
        fixed (byte* questionPtr = question)
        {
            fixed (byte* answerPtr = answer)
            {
                if (((delegate* unmanaged[Cdecl]<byte*, int, byte*, int, int*, int>)function)(questionPtr, question.Length, answerPtr, answer.Length, &length) != 0)
                {
                    return null;
                }
            }
        }

        return EntitlementWire.ReadAnswer(answer.AsSpan(0, length), out isAdmitted);
    }

    /// <summary>
    /// Ends the use of the library by this object. The library itself stays loaded: it has a runtime with threads of its own, which
    /// can't be unloaded; taking it out of the memory would end the whole program. Loading it again gives the same one.
    /// </summary>
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this._libraryHandle = 0;
    }

    /// <summary>Returns the default filesystem probe paths searched for <c>HNMO.Security.Native</c>.</summary>
    /// <returns>Ordered candidate file paths relative to <see cref="AppContext.BaseDirectory"/>.</returns>
    internal static IReadOnlyList<string> GetDefaultCandidatePaths()
    {
        var baseDir = AppContext.BaseDirectory;
        var nativeFileName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "HNMO.Security.Native.dll"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? "libHNMO.Security.Native.dylib"
                : "libHNMO.Security.Native.so";

        var portableRid = NativeRequirement.CurrentRid;

        return
        [
            Path.Combine(baseDir, nativeFileName),
            Path.Combine(baseDir, "Native", nativeFileName),
            Path.Combine(baseDir, "runtimes", RuntimeInformation.RuntimeIdentifier, "native", nativeFileName),
            Path.Combine(baseDir, "runtimes", portableRid, "native", nativeFileName),
        ];
    }

    /// <summary>
    /// Makes the first call into a loaded library and asks for its version. It has to be this function: the native runtime
    /// sets itself up inside its first call and changes its stack-protection value there. A function with a stack buffer
    /// (every signature check has one) that is called first would then end the whole process.
    /// </summary>
    private static bool StartRuntime(nint handle)
        => ((delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(handle, "hnmo_security_abi_version"))() is FirstAbiVersion or EntitlementAbiVersion;

    private static bool HasRequiredExports(nint handle)
    {
        if (handle == 0)
        {
            return false;
        }

        foreach (var exportName in RequiredExports)
        {
            if (!NativeLibrary.TryGetExport(handle, exportName, out _))
            {
                return false;
            }
        }

        return true;
    }

    private bool TryGetRequiredExport(string exportName, out nint fnPtr)
    {
        if (this._libraryHandle != 0 && NativeLibrary.TryGetExport(this._libraryHandle, exportName, out fnPtr))
        {
            return true;
        }

        if (this._requireNative)
        {
            throw new InvalidOperationException(
                $"Required native security export '{exportName}' is unavailable because '{NativeLibraryName}' is not loaded.");
        }

        fnPtr = 0;
        return false;
    }
}
