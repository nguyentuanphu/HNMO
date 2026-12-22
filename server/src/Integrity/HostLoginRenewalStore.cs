// <copyright file="HostLoginRenewalStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// Reads the host sign-in renewal (<see cref="HostLoginRenewal"/>) from the folder's shared Hub state
/// (<c>save/developer-hub.json</c>), for the launcher and every realm's server alike. Whatever can't be read or verified
/// gives <see cref="HostLoginStatus.NotApplicable"/>: a damaged file never locks a host out.
/// </summary>
public static class HostLoginRenewalStore
{
    /// <summary>JSON property name matching <c>DeveloperHubState.HubOutages</c>.</summary>
    public const string OutagesPropertyName = "HubOutages";

    /// <summary>JSON property name matching <c>DeveloperHubState.FirstHubUnreachableUtc</c>.</summary>
    public const string UnreachableSincePropertyName = "FirstHubUnreachableUtc";

    /// <summary>How long the Hub may be unreachable, without a break, before the restrictions wait for it.</summary>
    public static readonly TimeSpan UnreachableGrace = TimeSpan.FromDays(14);

    /// <summary>Gets or sets a status for tests, by save folder.</summary>
    internal static Func<string, HostLoginStatus?>? OverrideForTests { get; set; }

    /// <summary>Gets or sets the public key of the signed policy for tests.</summary>
    internal static byte[]? PolicyKeyForTests { get; set; }

    /// <summary>Gets or sets the public key of the signed account link for tests.</summary>
    internal static byte[]? LinkKeyForTests { get; set; }

    /// <summary>Gets or sets the machine id for tests.</summary>
    internal static string? MachineIdForTests { get; set; }

    /// <summary>Reads the state of a save folder.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="nowUtc">This computer's time, used only for how long the Hub has been unreachable; none: now.</param>
    /// <returns>The state.</returns>
    public static HostLoginStatus Read(string? saveDirectory, DateTimeOffset? nowUtc = null)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return HostLoginStatus.NotApplicable;
        }

        if (OverrideForTests?.Invoke(saveDirectory) is { } forced)
        {
            return forced;
        }

        try
        {
            var file = Path.Combine(saveDirectory, HubFolderLimits.StateFileName);
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject state
                ? Evaluate(state, saveDirectory, nowUtc ?? DateTimeOffset.UtcNow)
                : HostLoginStatus.NotApplicable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            return HostLoginStatus.NotApplicable;
        }
    }

    /// <summary>Reads the time the Hub signed the stored policy, verified.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The time, or <see langword="null"/>.</returns>
    public static DateTimeOffset? ReadSignedTime(string? saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return null;
        }

        try
        {
            var file = Path.Combine(saveDirectory, HubFolderLimits.StateFileName);
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject state
                ? VerifiedPolicy(state)?.IssuedAt
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Closes an outage in the state file's JSON after an answer of the Hub (the launcher's side of
    /// <c>DeveloperHub</c>, which does the same on its typed state).
    /// </summary>
    /// <param name="state">The state file's JSON, changed in place.</param>
    /// <param name="localNow">This computer's time.</param>
    /// <param name="hubNow">The Hub's time, if named.</param>
    /// <param name="lastSignedIso">The signed time stored before this answer.</param>
    public static void CloseOutage(JsonObject state, DateTimeOffset localNow, DateTimeOffset? hubNow, string? lastSignedIso)
    {
        ArgumentNullException.ThrowIfNull(state);
        var since = TimeOf(state[UnreachableSincePropertyName]);
        if (since is null)
        {
            return;
        }

        var before = OutagesOf(state);
        var after = HostLoginRenewal.CloseOutage(before, since, localNow, hubNow, TimeOf(lastSignedIso));
        if (!ReferenceEquals(before, after))
        {
            state[OutagesPropertyName] = JsonSerializer.SerializeToNode(after);
        }

        state[UnreachableSincePropertyName] = null;
    }

    private static HostLoginStatus Evaluate(JsonObject state, string saveDirectory, DateTimeOffset nowUtc)
    {
        if (VerifiedPolicy(state) is not { HostLogin: { Enabled: true, Exempt: false, Paid: false } claim } policy)
        {
            return HostLoginStatus.NotApplicable;
        }

        var since = TimeOf(state[UnreachableSincePropertyName]);
        return HostLoginRenewal.Evaluate(new HostLoginInputs(
            claim,
            policy.IssuedAt,
            SignedInAt(state),
            OutagesOf(state),
            HasPaidLicence(state, saveDirectory, nowUtc),
            DeveloperHubAddress.Url.Length > 0 && since is { } from && nowUtc - from >= UnreachableGrace));
    }

    /// <summary>
    /// The stored policy with its signature and computer checked at the time the Hub signed it: neither its age nor this
    /// computer's clock changes what the Hub said.
    /// </summary>
    private static FeaturePolicyClaims? VerifiedPolicy(JsonObject state)
    {
        if ((state["FeaturePolicy"] ?? state["featurePolicy"]) is not JsonObject policy
            || TimeOf(policy["issuedAt"]) is not { } issuedAt)
        {
            return null;
        }

        var key = PolicyKeyForTests ?? IntegrityVerifier.LoadEmbeddedLicenceKeyPem();
        if (key is not { Length: > 0 })
        {
            return null;
        }

        var result = FeaturePolicyVerifier.Verify(
            JsonSerializer.SerializeToUtf8Bytes(policy),
            key,
            MachineId,
            issuedAt,
            0,
            HostMachineIdentity.LegacyMachineId);
        return result.IsValid ? result.Claims : null;
    }

    private static string MachineId => MachineIdForTests ?? HostMachineIdentity.MachineId;

    private static DateTimeOffset? SignedInAt(JsonObject state)
    {
        if (state[HostAccountLinkStore.LinkPropertyName] is not JsonObject link
            || TextOf(link["Payload"]) is not { Length: > 0 } payload
            || JsonNode.Parse(Convert.FromBase64String(payload)) is not JsonObject claims
            || claims["signedInAtUtc"] is null
            || TimeOf(claims["issuedAtUtc"]) is not { } issuedAt)
        {
            return null;
        }

        // A receipt which has expired since still says when the host signed in, so it is checked at its own time.
        var result = HostLinkVerifier.VerifyWithTestKey(
            payload,
            TextOf(link["Signature"]),
            null,
            MachineId,
            HostMachineIdentity.LegacyMachineId,
            nowUtc: issuedAt,
            overridePublicKeyPem: LinkKeyForTests);
        return result is { IsValid: true, Claims: { SignedInAtUtc: { } signedIn } verified } && signedIn <= verified.IssuedAtUtc
            ? signedIn
            : null;
    }

    private static bool HasPaidLicence(JsonObject state, string saveDirectory, DateTimeOffset nowUtc)
    {
        if (LicenceFileOf(saveDirectory) is not { } file)
        {
            return false;
        }

        var bytes = File.ReadAllBytes(file);
        if (LicenceIdOf(bytes) is { } id
            && state["WithdrawnLicences"] is JsonArray withdrawn
            && withdrawn.Any(w => string.Equals(TextOf(w), id, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var today = DateOnly.FromDateTime(nowUtc.UtcDateTime);
        return new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }
            .Select(season => PlayerLicense.CheckWithEmbeddedKeys(bytes, MachineId, today, HostMachineIdentity.LegacyMachineId, season))
            .Any(licence => licence is { IsValid: true, FeatureAddonOnly: false } && licence.MaximumPlayers > PlayerLicense.DefaultMaximumPlayers);
    }

    /// <summary>The installed licence file, where the server looks for it too.</summary>
    private static string? LicenceFileOf(string saveDirectory)
    {
        var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(saveDirectory)));
        if (root is null)
        {
            return null;
        }

        var server = Path.Combine(root, "server");
        var settings = Path.Combine(saveDirectory, HostSettingsStore.FileName);
        var configured = File.Exists(settings) ? HostSettingsStore.TryLoad(settings)?.LicenseFilePath : null;
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            candidates.Add(Path.Combine(root, configured));
            candidates.Add(Path.Combine(server, configured));
        }

        candidates.Add(Path.Combine(root, PlayerLicense.FileName));
        candidates.Add(Path.Combine(server, PlayerLicense.FileName));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? LicenceIdOf(byte[] licence)
    {
        try
        {
            var payload = TextOf(JsonNode.Parse(Encoding.UTF8.GetString(licence))?["payload"]);
            return payload is null ? null : TextOf(JsonNode.Parse(Convert.FromBase64String(payload))?["id"]);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IReadOnlyList<HubOutage> OutagesOf(JsonObject state)
    {
        if (state[OutagesPropertyName] is not JsonArray list)
        {
            return [];
        }

        var result = new List<HubOutage>(list.Count);
        foreach (var entry in list)
        {
            if (entry is JsonObject outage
                && TimeOf(outage[nameof(HubOutage.FromUtc)]) is { } from
                && TimeOf(outage[nameof(HubOutage.ToUtc)]) is { } to)
            {
                result.Add(new HubOutage(from, to));
            }
        }

        return result;
    }

    private static string? TextOf(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static DateTimeOffset? TimeOf(JsonNode? node) => TimeOf(TextOf(node));

    private static DateTimeOffset? TimeOf(string? text)
        => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            ? time
            : null;
}
