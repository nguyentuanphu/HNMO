// <copyright file="HostReferralService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Provides fail-closed, Hub-driven Host Referral Invite state for AdminPanel.
/// </summary>
public interface IHostReferralService
{
    /// <summary>
    /// Returns the validated referral card state when <c>referral:host-program</c> is enabled, or <c>null</c> (fail-closed).
    /// </summary>
    HostReferralCardState? GetCardState();

    /// <summary>
    /// Validates and persists a Hub-signed referral card payload.
    /// </summary>
    bool TryAcceptState(string jsonPayload);
}

/// <summary>
/// Validates <see cref="HostReferralCardState"/> against <c>host-referral-program.schema.json</c> invariants.
/// </summary>
public static class HostReferralValidator
{
    /// <summary>Canonical Hub feature identifier.</summary>
    public const string FeatureId = "referral:host-program";

    /// <summary>Milestone thresholds defined by the contract.</summary>
    public static readonly int[] MilestoneThresholds = [1, 3, 5, 10];

    private static readonly Regex ReferralCodeRegex = new(
        "^[A-Z0-9]{6,16}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Validates that the state is schema-valid and explicitly enabled; otherwise fails closed.
    /// </summary>
    public static bool IsEnabledAndValid(HostReferralCardState? state)
    {
        if (state is null
            || state.SchemaVersion != 1
            || state.MasterSwitch is null
            || !string.Equals(state.MasterSwitch.FeatureId, FeatureId, StringComparison.Ordinal)
            || state.MasterSwitch.DefaultEnabled
            || !state.MasterSwitch.Enabled
            || !state.MasterSwitch.FailClosedWhenPolicyInvalid
            || state.MasterSwitch.Revision < 0
            || string.IsNullOrWhiteSpace(state.ReferralCode)
            || !ReferralCodeRegex.IsMatch(state.ReferralCode)
            || state.QualifiedHostsCount < 0
            || state.MonthlyQualificationsRemaining < 0
            || state.Milestones is not { Count: 4 }
            || state.Invariants is null
            || !state.Invariants.NoCashPayouts
            || !state.Invariants.NoPricingInContract
            || !state.Invariants.ZeroGitHubLinksInUi)
        {
            return false;
        }

        for (var i = 0; i < MilestoneThresholds.Length; i++)
        {
            var tier = state.Milestones[i];
            if (tier is null
                || tier.RequiredQualifiedHosts != MilestoneThresholds[i]
                || tier.Title is null
                || string.IsNullOrWhiteSpace(tier.Title.En)
                || string.IsNullOrWhiteSpace(tier.Title.Vi))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Builds the canonical copyable invite link (<c>https://hnmo.au/?ref=...</c>).
    /// </summary>
    public static string? BuildInviteUrl(string? referralCode)
    {
        if (string.IsNullOrWhiteSpace(referralCode) || !ReferralCodeRegex.IsMatch(referralCode))
        {
            return null;
        }

        return $"https://hnmo.au/?ref={referralCode}";
    }

    /// <summary>
    /// Computes the milestone progress percentage (<c>0..100</c>) across the <c>1 / 3 / 5 / 10</c> ladder.
    /// </summary>
    public static int ComputeProgressPercent(int qualifiedHostsCount)
    {
        if (qualifiedHostsCount <= 0)
        {
            return 0;
        }

        return qualifiedHostsCount >= 10 ? 100 : qualifiedHostsCount * 10;
    }

    /// <summary>
    /// Returns the 5-host (Tier 3) gift state when <paramref name="state"/> is valid, enabled, and has reached
    /// at least 5 qualified hosts; otherwise returns <see langword="null"/> (fail-closed).
    /// </summary>
    public static ReferralMilestoneTier? GetUnlockedFiveHostGift(HostReferralCardState? state)
    {
        if (!IsEnabledAndValid(state) || state!.QualifiedHostsCount < 5)
        {
            return null;
        }

        return state.Milestones.FirstOrDefault(m => m.RequiredQualifiedHosts == 5);
    }
}

/// <inheritdoc />
public sealed class HostReferralService : IHostReferralService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
    };

    private readonly string _stateFilePath;
    private readonly object _gate = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="HostReferralService"/> class using the default save directory.
    /// </summary>
    public HostReferralService(IHostSettingsService? hostSettings = null)
        : this(ResolveDefaultPath(hostSettings))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="HostReferralService"/> class with an explicit state file path.
    /// </summary>
    public HostReferralService(string stateFilePath)
    {
        this._stateFilePath = Path.GetFullPath(stateFilePath);
    }

    /// <inheritdoc />
    public HostReferralCardState? GetCardState()
    {
        lock (this._gate)
        {
            if (!File.Exists(this._stateFilePath))
            {
                return null;
            }

            try
            {
                var json = File.ReadAllText(this._stateFilePath, Encoding.UTF8);
                var state = JsonSerializer.Deserialize<HostReferralCardState>(json, JsonOptions);
                return HostReferralValidator.IsEnabledAndValid(state) ? state : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }
    }

    /// <inheritdoc />
    public bool TryAcceptState(string jsonPayload)
    {
        if (string.IsNullOrWhiteSpace(jsonPayload))
        {
            return false;
        }

        HostReferralCardState? candidate;
        try
        {
            candidate = JsonSerializer.Deserialize<HostReferralCardState>(jsonPayload, JsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }

        if (!HostReferralValidator.IsEnabledAndValid(candidate))
        {
            return false;
        }

        lock (this._gate)
        {
            var dir = Path.GetDirectoryName(this._stateFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = this._stateFilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(candidate, JsonOptions), new UTF8Encoding(false));
            File.Move(tmp, this._stateFilePath, overwrite: true);
            return true;
        }
    }

    private static string ResolveDefaultPath(IHostSettingsService? hostSettings)
    {
        var baseDir = hostSettings is not null && !string.IsNullOrWhiteSpace(hostSettings.SettingsFilePath)
            ? Path.GetDirectoryName(Path.GetFullPath(hostSettings.SettingsFilePath)) ?? "."
            : Path.Combine(AppContext.BaseDirectory, "save");
        return Path.Combine(baseDir, "host-referral-state.json");
    }
}
