// <copyright file="PlayerLicense.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Integrity;

using System.Text;
using System.Text.Json;
using HNMO.Interfaces;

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
public sealed record PlayerLicense(bool IsValid, int MaximumPlayers, string? Licensee, DateOnly? Expires, string Message, IReadOnlyList<string>? Seasons = null, int Folders = PlayerLicense.DefaultFolders)
{
    /// <summary>The HNMO folders a licence lets run at once on its computer when it names none (older licences).</summary>
    public const int DefaultFolders = 1;

    /// <summary>The most HNMO folders a licence may let run at once on its computer.</summary>
    public const int MaximumFolders = 50;

    /// <summary>The players in the game at once without a license.</summary>
    public const int DefaultMaximumPlayers = 10;

    /// <summary>The license file's name, next to the start files of the folder (or in the server folder).</summary>
    public const string FileName = "license.hnmo";

    /// <summary>
    /// Gets the id of this computer for a license bound to it (owner's choice, 2026-11-21): the first 16 hex digits of the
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
    public static PlayerLicense CheckWithEmbeddedKeys(byte[]? fileBytes, string machineId, DateOnly today, string? legacyMachineId = null, string? season = null)
    {
        var buildKey = IntegrityVerifier.LoadEmbeddedPublicKeyPem();
        if (buildKey is null)
        {
            return Default($"No public key is embedded: up to {DefaultMaximumPlayers} players at once.");
        }

        var result = Check(fileBytes, buildKey, machineId, today, legacyMachineId, season);

        // The hub's licence key, then the build key used before 1.0.4 (licences signed with it stay valid).
        foreach (var otherKey in new[] { IntegrityVerifier.LoadEmbeddedLicenceKeyPem(), IntegrityVerifier.LoadEmbeddedLegacyBuildKeyPem() })
        {
            if (result.IsValid || otherKey is null)
            {
                continue;
            }

            var withOtherKey = Check(fileBytes, otherKey, machineId, today, legacyMachineId, season);
            if (withOtherKey.IsValid || !withOtherKey.Message.Contains("signature", StringComparison.Ordinal))
            {
                return withOtherKey;
            }
        }

        return result;
    }

    /// <summary>
    /// Reads and checks a license file.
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
    {
        if (fileBytes is null)
        {
            return Default($"No license: up to {DefaultMaximumPlayers} players at once.");
        }

        try
        {
            using var file = JsonDocument.Parse(fileBytes);
            var payload = Convert.FromBase64String(file.RootElement.GetProperty("payload").GetString() ?? string.Empty);
            var signature = Convert.FromBase64String(file.RootElement.GetProperty("signature").GetString() ?? string.Empty);
            if (!IntegrityVerifier.VerifySignature(payload, signature, publicKeyPem))
            {
                return Default($"The license's signature is not valid: up to {DefaultMaximumPlayers} players at once.");
            }

            using var license = JsonDocument.Parse(payload);
            var root = license.RootElement;
            var maximum = root.GetProperty("maxPlayers").GetInt32();
            var licensee = root.TryGetProperty("licensee", out var name) ? name.GetString() : null;
            DateOnly? expires = root.TryGetProperty("expires", out var date) && date.ValueKind == JsonValueKind.String
                ? DateOnly.ParseExact(date.GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : null;
            var machine = root.TryGetProperty("machine", out var bound) && bound.ValueKind == JsonValueKind.String ? bound.GetString() : null;
            if (maximum < 1)
            {
                return Default("The license allows no players; ignored.");
            }

            if (expires is { } end && today > end)
            {
                return Default($"The license of {licensee} expired on {end:yyyy-MM-dd}: up to {DefaultMaximumPlayers} players at once.");
            }

            if (!string.IsNullOrEmpty(machine)
                && !string.Equals(machine, machineId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(machine, legacyMachineId, StringComparison.OrdinalIgnoreCase))
            {
                return Default($"The license of {licensee} is for another computer (this one is {machineId}): up to {DefaultMaximumPlayers} players at once.");
            }

            List<string>? seasons = null;
            if (root.TryGetProperty("seasons", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                seasons = list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => HnmoSeasonInstance.Parse(e.GetString())).Distinct().ToList();
                var current = HnmoSeasonInstance.Parse(season ?? HnmoSeasonInstance.Current);
                if (!seasons.Contains(current))
                {
                    return Default($"The license of {licensee} doesn't include this season ({current}): up to {DefaultMaximumPlayers} players at once.") with { Seasons = seasons };
                }
            }

            var until = expires is { } last ? $" until {last:yyyy-MM-dd}" : string.Empty;
            return new PlayerLicense(true, maximum, licensee, expires, $"Licensed to {licensee}: up to {maximum} players at once{until}.", seasons, FoldersOf(root));
        }
        catch (Exception error) when (error is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return Default($"The license file can't be read: up to {DefaultMaximumPlayers} players at once.");
        }
    }

    /// <summary>The folders a licence's payload allows: its <c>folders</c> within 1..50, or 1 when it names none.</summary>
    /// <param name="payload">The licence JSON.</param>
    /// <returns>The folders.</returns>
    private static int FoldersOf(JsonElement payload)
        => payload.TryGetProperty("folders", out var folders) && folders.ValueKind == JsonValueKind.Number && folders.TryGetInt32(out var count)
            ? Math.Clamp(count, DefaultFolders, MaximumFolders)
            : DefaultFolders;
}
