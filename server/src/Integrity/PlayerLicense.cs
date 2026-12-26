// <copyright file="PlayerLicense.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Integrity;

using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// The player limit of an HNMO folder. Without a license, <see cref="DefaultMaximumPlayers"/> players may be
/// in the game at once. A license file (<see cref="FileName"/>), signed with the owner's private key (the
/// same Ed25519 key as the build integrity manifest), raises it for one host: optionally until a date and
/// optionally only on one computer (<see cref="MachineId"/>).
/// </summary>
/// <remarks>
/// File format (JSON): <c>{ "payload": "&lt;base64 of the license JSON&gt;", "signature": "&lt;base64 Ed25519 signature over the payload bytes&gt;" }</c>;
/// the license JSON: <c>{ "licensee": "…", "maxPlayers": 50, "expires": "2027-12-31" | null, "machine": "&lt;machine id&gt;" | null, "issued": "…" }</c>.
/// A licence may add <c>"folders": 1..50</c> (signed like the rest; 1 when missing): how many HNMO folders may run at once
/// on its computer while the HNMO developer's hub has the folder limit switched on.
/// </remarks>
public sealed record PlayerLicense(bool IsValid, int MaximumPlayers, string? Licensee, DateOnly? Expires, string Message, IReadOnlyList<string>? Seasons = null, int Folders = PlayerLicense.DefaultFolders, IReadOnlyList<string>? Features = null, bool FeatureAddonOnly = false, string? OtherMachine = null)
{
    /// <summary>The HNMO folders a licence lets run at once on its computer when it names none (older licences).</summary>
    public const int DefaultFolders = SecurityLicenseParser.DefaultFolders;

    /// <summary>The most HNMO folders a licence may let run at once on its computer.</summary>
    public const int MaximumFolders = SecurityLicenseParser.MaximumFolders;

    /// <summary>The players in the game at once without a license.</summary>
    public const int DefaultMaximumPlayers = SecurityLicenseParser.DefaultMaximumPlayers;

    /// <summary>The license file's name, next to the start files of the folder (or in the server folder).</summary>
    public const string FileName = HNMO.Interfaces.FolderLicenceFiles.OldFileName;

    /// <summary>Gets the id of this computer for a license bound to it (owner's choice, 2026-11-21): the first 16 hex digits of the
    /// SHA-256 of the system's own id (Windows MachineGuid, Linux /etc/machine-id, macOS IOPlatformUUID), which renaming
    /// the computer doesn't change. Where the system has none, the computer's name (<see cref="LegacyMachineId"/>).
    /// The server writes it to its log at startup.
    /// </summary>
    public static string MachineId => HostMachineIdentity.MachineId;

    /// <summary>
    /// Gets the id earlier HNMO versions used: the first 16 hex digits of the SHA-256 of the computer's name. Licences
    /// issued for it are still accepted on this computer.
    /// </summary>
    public static string LegacyMachineId => HostMachineIdentity.LegacyMachineId;

    /// <summary>
    /// Gets a value indicating whether this valid licence carries paid commercial entitlements
    /// (explicit add-on-only flag, licensed commercial features, or multiple concurrent folders)
    /// even when its player cap stays at <see cref="DefaultMaximumPlayers"/>.
    /// </summary>
    public bool HasCommercialAddonEntitlement =>
        this.FeatureAddonOnly
        || this.Features is { Count: > 0 }
        || this.Folders > DefaultFolders;

    /// <summary>Gets the computer id a genuine licence is bound to when it isn't this computer's; otherwise <c>null</c>.</summary>
    public string? OtherMachine { get; init; } = OtherMachine;

    /// <summary>The id made from a system id.</summary>
    /// <param name="systemId">The system's own id (MachineGuid, machine-id, IOPlatformUUID).</param>
    /// <returns>The id, or <c>null</c> for an empty one.</returns>
    public static string? MachineIdOf(string? systemId) => HostMachineIdentity.MachineIdOf(systemId);

    /// <summary>The limit without a (valid) license.</summary>
    /// <param name="message">Why.</param>
    /// <returns>The default.</returns>
    public static PlayerLicense Default(string message) => new(false, DefaultMaximumPlayers, null, null, message);

    /// <summary>
    /// Reads and checks a license file against the HNMO build key and, once embedded, the developer hub's licence key.
    /// </summary>
    /// <param name="fileBytes">The file's content; <c>null</c> when there is none.</param>
    /// <param name="machineId">This computer's id.</param>
    /// <param name="today">Today's date.</param>
    /// <returns>The license, or the default limit with the reason.</returns>
    /// <param name="legacyMachineId">The id earlier versions used for this computer, also accepted (<see cref="LegacyMachineId"/>).</param>
    /// <param name="season">The season of this program (<see cref="HnmoSeasonInstance.Current"/> when null).</param>
    public static PlayerLicense CheckWithEmbeddedKeys(byte[]? fileBytes, string machineId, DateOnly today, string? legacyMachineId = null, string? season = null)
        => CheckWithEmbeddedKeys(fileBytes, machineId, today, legacyMachineId, season, legacyRetired: false);

    /// <summary>
    /// Reads and checks a license file against the HNMO build key and, once embedded, the developer hub's licence key,
    /// honouring retired legacy computer-name bindings.
    /// </summary>
    /// <param name="fileBytes">The file's content; <c>null</c> when there is none.</param>
    /// <param name="machineId">This computer's id.</param>
    /// <param name="today">Today's date.</param>
    /// <param name="legacyMachineId">The id earlier versions used for this computer, also accepted when allowed.</param>
    /// <param name="season">The season of this program (<see cref="HnmoSeasonInstance.Current"/> when null).</param>
    /// <param name="legacyRetired"><c>true</c> when this licence's legacy computer-name binding was retired by the Hub.</param>
    /// <returns>The license, or the default limit with the reason.</returns>
    public static PlayerLicense CheckWithEmbeddedKeys(byte[]? fileBytes, string machineId, DateOnly today, string? legacyMachineId, string? season, bool legacyRetired)
    {
        var buildKey = IntegrityVerifier.LoadEmbeddedPublicKeyPem();
        if (buildKey is null)
        {
            return Default($"No public key is embedded: up to {DefaultMaximumPlayers} players at once.");
        }

        var result = Check(fileBytes, buildKey, machineId, today, legacyMachineId, season, legacyRetired);

        // The hub's licence key, then the build key used before 1.0.4 (licences signed with it stay valid).
        foreach (var otherKey in new[] { IntegrityVerifier.LoadEmbeddedLicenceKeyPem(), IntegrityVerifier.LoadEmbeddedLegacyBuildKeyPem() })
        {
            if (result.IsValid || otherKey is null)
            {
                continue;
            }

            var withOtherKey = Check(fileBytes, otherKey, machineId, today, legacyMachineId, season, legacyRetired);
            if (withOtherKey.IsValid || !withOtherKey.Message.Contains("signature", StringComparison.Ordinal))
            {
                return withOtherKey;
            }
        }

        return result;
    }

    /// <summary>
    /// Reads and checks a license file via <see cref="HNMO.Security.Core"/> and <c>HNMO.Security.Native</c> (when loaded).
    /// </summary>
    /// <param name="fileBytes">The file's content; <c>null</c> when there is none.</param>
    /// <param name="publicKeyPem">The public key (PEM).</param>
    /// <param name="machineId">This computer's id.</param>
    /// <param name="today">Today's date.</param>
    /// <returns>The license, or the default limit with the reason.</returns>
    /// <param name="legacyMachineId">The id earlier versions used for this computer, also accepted.</param>
    /// <param name="season">The season of this program (<see cref="HnmoSeasonInstance.Current"/> when null): a licence that
    /// names its seasons covers only those; one that names none covers all (older licences).</param>
    public static PlayerLicense Check(byte[]? fileBytes, byte[] publicKeyPem, string machineId, DateOnly today, string? legacyMachineId = null, string? season = null)
        => Check(fileBytes, publicKeyPem, machineId, today, legacyMachineId, season, legacyRetired: false);

    /// <summary>
    /// Reads and checks a license file via <see cref="HNMO.Security.Core"/> and <c>HNMO.Security.Native</c> (when loaded),
    /// honouring the licence's signed <c>legacyAllowed</c> claim and Hub-retired legacy bindings.
    /// </summary>
    /// <param name="fileBytes">The file's content; <c>null</c> when there is none.</param>
    /// <param name="publicKeyPem">The public key (PEM).</param>
    /// <param name="machineId">This computer's id.</param>
    /// <param name="today">Today's date.</param>
    /// <param name="legacyMachineId">The id earlier versions used for this computer, also accepted when allowed.</param>
    /// <param name="season">The season of this program (<see cref="HnmoSeasonInstance.Current"/> when null).</param>
    /// <param name="legacyRetired"><c>true</c> when this licence's legacy computer-name binding was retired by the Hub.</param>
    /// <returns>The license, or the default limit with the reason.</returns>
    public static PlayerLicense Check(byte[]? fileBytes, byte[] publicKeyPem, string machineId, DateOnly today, string? legacyMachineId, string? season, bool legacyRetired)
    {
        var resolvedSeason = season is not null
            ? SecurityLicenseParser.NormalizeSeasonKey(season)
            : HnmoSeasonInstance.Current;

        // If native binary is loaded, run C-ABI license gate first; if signature/constraint fails natively, clamp immediately.
        if (IntegrityVerifier.IsNativeSecurityLoaded && fileBytes is not null)
        {
            var nativeCheck = IntegrityVerifier.GetSecurityBridge().ValidateLicense(fileBytes, publicKeyPem, machineId, today, legacyMachineId, resolvedSeason);
            if (!nativeCheck.IsValid)
            {
                // Run managed parser cleanly to produce the exact contextual diagnostic message matching native status.
                var detailedError = SecurityLicenseParser.Verify(fileBytes, publicKeyPem, machineId, today, legacyMachineId, resolvedSeason, legacyRetired);
                return new PlayerLicense(false, DefaultMaximumPlayers, detailedError.Licensee, detailedError.Expires, detailedError.Message, detailedError.Seasons, OtherMachine: detailedError.OtherMachine);
            }
        }

        var parsed = SecurityLicenseParser.Verify(fileBytes, publicKeyPem, machineId, today, legacyMachineId, resolvedSeason, legacyRetired);
        return new PlayerLicense(
            parsed.IsValid,
            parsed.MaximumPlayers,
            parsed.Licensee,
            parsed.Expires,
            parsed.Message,
            parsed.Seasons,
            parsed.Folders,
            parsed.Features,
            parsed.FeatureAddonOnly,
            parsed.OtherMachine);
    }
}
