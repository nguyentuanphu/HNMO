// <copyright file="FunLuckyModeService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.FunMode;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.LiveReload;
using HNMO.Persistence;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging;

/// <summary>Tri-state outcome of persisting a <c>[Fun/Clone]</c> copy into a player's bag.</summary>
public enum FunCloneSaveOutcome
{
    /// <summary>Committed to persistence cleanly.</summary>
    Saved,

    /// <summary>Guaranteed nothing was persisted (bag full, backup/temp storage open, add rejected, or conflict).</summary>
    CertainNotSaved,

    /// <summary>Save threw an unexpected error or returned <see langword="false"/>; do NOT refund daily cap.</summary>
    UncertainSaveFailure,
}

/// <summary>
/// Per-season Fun / Lucky x2 Mode configuration persisted in per-season JSON settings
/// under <c>funLuckyModeConfig</c> (all flags <c>DEFAULT OFF</c>, zero database migrations).
/// </summary>
public sealed class FunLuckyModeConfig
{
    /// <summary>Initializes a new instance of the <see cref="FunLuckyModeConfig"/> class with all options disabled.</summary>
    public FunLuckyModeConfig()
    {
    }

    /// <summary>Gets or sets the configuration schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether Fun / Lucky x2 Mode is enabled for this season.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the Lucky x2 bonus clone chance percentage (hard-clamped 0..25).</summary>
    [JsonPropertyName("luckyDoubleChancePercent")]
    public int LuckyDoubleChancePercent { get; set; }

    /// <summary>Gets or sets a value indicating whether the GM-only <c>/dup</c> command is enabled.</summary>
    [JsonPropertyName("gmCloneCommandEnabled")]
    public bool GmCloneCommandEnabled { get; set; }

    /// <summary>Gets or sets the per-GM daily clone cap (clamped 1..100, Australia/Sydney day boundary).</summary>
    [JsonPropertyName("maxDailyGmClones")]
    public int MaxDailyGmClones { get; set; } = 10;

    /// <summary>Gets or sets a value indicating whether <c>[Fun/Clone]</c> items are bound to the account.</summary>
    [JsonPropertyName("bindFunClonesToAccount")]
    public bool BindFunClonesToAccount { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the nostalgic Vault / Chaos Machine &lt;= 2s dupe ritual is enabled.
    /// </summary>
    [JsonPropertyName("nostalgicVaultChaosRitualEnabled")]
    public bool NostalgicVaultChaosRitualEnabled { get; set; }

    /// <summary>
    /// Gets or sets the per-player daily cap for nostalgic Vault / Chaos Machine dupe rituals (clamped 1..20, default 3).
    /// </summary>
    [JsonPropertyName("maxDailyRitualClonesPerPlayer")]
    public int MaxDailyRitualClonesPerPlayer { get; set; } = 3;

    /// <summary>Creates a fresh default-OFF <see cref="FunLuckyModeConfig"/> instance.</summary>
    /// <returns>A new default-OFF <see cref="FunLuckyModeConfig"/>.</returns>
    public static FunLuckyModeConfig CreateDefault() => new();

    /// <summary>Creates a normalized shallow copy of this configuration with clamped numeric bounds.</summary>
    /// <returns>A clamped <see cref="FunLuckyModeConfig"/>.</returns>
    public FunLuckyModeConfig CloneNormalized() => new()
    {
        SchemaVersion = this.SchemaVersion,
        Enabled = this.Enabled,
        LuckyDoubleChancePercent = Math.Clamp(this.LuckyDoubleChancePercent, 0, FunLuckyModeService.MaxLuckyDoubleChancePercent),
        GmCloneCommandEnabled = this.GmCloneCommandEnabled,
        MaxDailyGmClones = Math.Clamp(this.MaxDailyGmClones, 1, FunLuckyModeService.MaxDailyGmClonesCap),
        BindFunClonesToAccount = this.BindFunClonesToAccount,
        NostalgicVaultChaosRitualEnabled = this.NostalgicVaultChaosRitualEnabled,
        MaxDailyRitualClonesPerPlayer = Math.Clamp(this.MaxDailyRitualClonesPerPlayer, 1, FunLuckyModeService.MaxDailyRitualClonesCap),
    };
}

/// <summary>
/// Container document for deserializing <c>funLuckyModeConfig</c> from per-season JSON settings.
/// </summary>
public sealed class FunLuckyModeSettingsDocument
{
    /// <summary>Initializes a new instance of the <see cref="FunLuckyModeSettingsDocument"/> class.</summary>
    public FunLuckyModeSettingsDocument()
    {
    }

    /// <summary>Gets or sets the Fun / Lucky x2 Mode configuration section.</summary>
    [JsonPropertyName("funLuckyModeConfig")]
    public FunLuckyModeConfig FunLuckyModeConfig { get; set; } = new();
}

/// <summary>
/// Trigger sources eligible for Lucky x2 bonus cloning.
/// </summary>
public enum LuckyDoubleTrigger : byte
{
    /// <summary>Opening a reward/event box.</summary>
    BoxOpen = 1,

    /// <summary>Successful Chaos Machine mix.</summary>
    ChaosMixSuccess = 2,

    /// <summary>Jewel drop event.</summary>
    JewelDrop = 3,
}

/// <summary>
/// Storage/window types eligible for the nostalgic &lt;= 2s dupe ritual.
/// </summary>
public enum VaultOrChaosRitualSource : byte
{
    /// <summary>Player Vault storage.</summary>
    Vault = 1,

    /// <summary>Chaos Machine storage.</summary>
    ChaosMachine = 2,
}

/// <summary>
/// Structured Admin audit log entry for Lucky x2 bonuses, GM <c>/dup</c> invocations, and 1-click Purges.
/// </summary>
/// <param name="Action">The action kind (<c>LuckyX2</c>, <c>GmDup</c>, or <c>Purge</c>).</param>
/// <param name="SeasonKey">Target season key.</param>
/// <param name="Actor">GM/Admin/system actor name.</param>
/// <param name="TargetItemDescription">Target item description or summary.</param>
/// <param name="Quantity">Number of items cloned or purged.</param>
/// <param name="RemainingDailyCap">Remaining daily GM <c>/dup</c> cap (if applicable).</param>
/// <param name="TimestampUtc">UTC timestamp of the event.</param>
public sealed record FunModeAuditEntry(
    string Action,
    string SeasonKey,
    string Actor,
    string TargetItemDescription,
    int Quantity,
    int? RemainingDailyCap,
    DateTimeOffset TimestampUtc);

/// <summary>
/// Result of a Lucky x2 roll attempt.
/// </summary>
/// <param name="Triggered">Whether a bonus clone was granted.</param>
/// <param name="ClonedItem">The newly cloned item with a fresh unique serial and <c>FunCloneTag</c>, or <see langword="null"/>.</param>
/// <param name="ReasonCode">Machine-readable outcome code.</param>
/// <param name="ReservedDate">Host-local date reserved when <c>reserveCap</c> was set, if any.</param>
public sealed record LuckyDoubleResult(
    bool Triggered,
    Item? ClonedItem,
    string ReasonCode,
    DateOnly? ReservedDate = null);

/// <summary>
/// Result of a GM <c>/dup</c> command invocation.
/// </summary>
/// <param name="Succeeded">Whether cloning succeeded.</param>
/// <param name="ClonedItems">The newly cloned items.</param>
/// <param name="RemainingDailyCap">Remaining daily <c>/dup</c> allowance for the GM.</param>
/// <param name="ReasonCode">Machine-readable outcome code.</param>
public sealed record GmDupResult(
    bool Succeeded,
    IReadOnlyList<Item> ClonedItems,
    int RemainingDailyCap,
    string ReasonCode);

/// <summary>
/// Immutable hot-reload snapshot of <see cref="FunLuckyModeConfig"/> bound to a monotonic revision.
/// </summary>
/// <param name="Revision">The monotonic hot-reload revision.</param>
/// <param name="SeasonKey">Target season key.</param>
/// <param name="Config">Validated Fun / Lucky x2 configuration.</param>
public sealed record FunLuckyModeSnapshot(
    long Revision,
    string SeasonKey,
    FunLuckyModeConfig Config);

/// <summary>
/// <c>FunCloneTag</c> helper reusing <see cref="GiftItemTag"/> and <see cref="GiftItemRegistry"/>
/// so <c>[Fun/Clone]</c> items require zero new database columns or EF migrations.
/// </summary>
public static class FunCloneTag
{
    /// <summary>Source prefix stored in <see cref="GiftItemTag.Source"/> for <c>[Fun/Clone]</c> items.</summary>
    public const string SourcePrefix = "FunClone";

    /// <summary>Visible English item tooltip tag.</summary>
    public const string TooltipEn = "[Fun/Clone]";

    /// <summary>Visible Vietnamese item tooltip tag.</summary>
    public const string TooltipVi = "[Vui/Bản sao]";

    /// <summary>Registers a <c>FunCloneTag</c> in <see cref="GiftItemRegistry"/> for a cloned item's unique serial.</summary>
    /// <param name="serial">The brand-new unique item serial.</param>
    /// <param name="bindToAccount">Whether to bind the clone to the account (blocks trade/market/store/drop/PK drop).</param>
    /// <param name="channel">Origin channel (e.g. <c>LuckyX2</c> or <c>GmDup</c>).</param>
    /// <param name="actorName">The actor who triggered the clone.</param>
    /// <param name="reason">Audit reason.</param>
    /// <param name="createdAtUtc">Creation UTC timestamp.</param>
    /// <returns>The registered <see cref="GiftItemTag"/>.</returns>
    public static GiftItemTag Register(
        Guid serial,
        bool bindToAccount,
        string channel,
        string actorName,
        string reason,
        DateTimeOffset createdAtUtc)
    {
        if (serial == Guid.Empty)
        {
            throw new ArgumentException("Cloned item must have a non-empty unique serial.", nameof(serial));
        }

        // [Fun/Clone] copies stay marked and bound to the account in every realm, even if bindFunClonesToAccount is false.
        _ = bindToAccount;
        var tag = new GiftItemTag(
            Serial: serial,
            IsGift: true,
            IsBound: true,
            GiftId: Guid.NewGuid(),
            Source: $"{SourcePrefix}:{channel}",
            GrantedBy: string.IsNullOrWhiteSpace(actorName) ? "system" : actorName.Trim(),
            Reason: reason,
            CreatedAtUtc: createdAtUtc);

        GiftItemRegistry.Register(tag);
        return tag;
    }

    /// <summary>Returns whether <paramref name="item"/> carries <c>FunCloneTag</c>.</summary>
    /// <param name="item">The item to inspect.</param>
    /// <returns><see langword="true"/> if the item is a <c>[Fun/Clone]</c> item.</returns>
    public static bool IsFunClone(Item? item)
        => item is not null && IsFunClone(item.Serial);

    /// <summary>Returns whether <paramref name="serial"/> carries <c>FunCloneTag</c>.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns><see langword="true"/> if registered as a <c>[Fun/Clone]</c> item.</returns>
    public static bool IsFunClone(Guid? serial)
        => serial is { } id && id != Guid.Empty && IsFunClone(GiftItemRegistry.GetTag(id));

    /// <summary>Returns whether <paramref name="tag"/> represents a <c>FunCloneTag</c>.</summary>
    /// <param name="tag">The tag to inspect.</param>
    /// <returns><see langword="true"/> if its source starts with <see cref="SourcePrefix"/>.</returns>
    public static bool IsFunClone(GiftItemTag? tag)
        => tag is not null && tag.Source.StartsWith(SourcePrefix, StringComparison.Ordinal);

    /// <summary>Returns the localized tooltip badge for a <c>[Fun/Clone]</c> item, or <see langword="null"/> for normal items.</summary>
    /// <param name="item">The item to inspect.</param>
    /// <param name="vietnamese">True for Vietnamese (<c>[Vui/Bản sao]</c>), false for English (<c>[Fun/Clone]</c>).</param>
    /// <returns>The tooltip tag or <see langword="null"/>.</returns>
    public static string? GetTooltipBadge(Item? item, bool vietnamese = false)
        => IsFunClone(item) ? (vietnamese ? TooltipVi : TooltipEn) : null;

    /// <summary>
    /// Cross-Host Arena and prestige leaderboard isolation guard (<c>zeroExternalLeak: true</c>).
    /// Always excludes <c>[Fun/Clone]</c> items regardless of <c>bindFunClonesToAccount</c>.
    /// </summary>
    /// <param name="item">The item considered for Cross-Host Arena passport export.</param>
    /// <returns><see langword="true"/> if the item may be exported; <see langword="false"/> if it is a <c>[Fun/Clone]</c> item.</returns>
    public static bool IsAllowedInCrossHostArenaExport(Item? item)
        => !IsFunClone(item);
}

/// <summary>
/// Implements Fun / Lucky x2 Mode (<c>Classic 0.97d</c>, <c>S6.3</c>, <c>S9</c>, <c>DEFAULT OFF</c>)
/// with 2-layer Hub/Host fail-closed gating, 0..25% Lucky x2 hooks, GM <c>/dup</c> daily caps,
/// Classic 0.97d purity guard, and Admin audit logging.
/// </summary>
public sealed class FunLuckyModeService
{
    /// <summary>Hub owner master switch key for Fun / Lucky x2 Mode (DEFAULT OFF).</summary>
    public const string HubSwitchKey = "fun_lucky_dupe_mode";

    /// <summary>Hard upper bound for Lucky x2 bonus chance percentage (25%).</summary>
    public const int MaxLuckyDoubleChancePercent = 25;

    /// <summary>Hard upper bound for per-GM daily <c>/dup</c> cap (100).</summary>
    public const int MaxDailyGmClonesCap = 100;

    /// <summary>Hard upper bound for per-player daily nostalgic Vault/Chaos ritual cap (20).</summary>
    public const int MaxDailyRitualClonesCap = 20;

    /// <summary>Maximum close/cancel window for the nostalgic Vault/Chaos dupe ritual (2 seconds).</summary>
    public static readonly TimeSpan NostalgicRitualWindow = TimeSpan.FromSeconds(2);

    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<TimeZoneInfo> _timeZone;
    private readonly string? _dailyCapFilePath;
    private readonly Lock _dailyCapGate = new();
    private readonly object _dailyCapLock = new();
    private readonly ConcurrentDictionary<(string Actor, DateOnly SydneyDate), int> _dailyGmCounts = new();
    private readonly ConcurrentDictionary<(string PlayerKey, DateOnly SydneyDate), int> _dailyRitualCounts = new();
    private readonly ConcurrentDictionary<string, PendingRitualState> _pendingRituals = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<FunModeAuditEntry> _auditLog = new();

    /// <summary>Gets the process-wide default <see cref="FunLuckyModeService"/> instance.</summary>
    public static FunLuckyModeService Default { get; } = new(dailyCapFilePath: ResolveDefaultDailyCapPath());

    /// <summary>
    /// Initializes a new instance of the <see cref="FunLuckyModeService"/> class.
    /// </summary>
    /// <param name="utcNow">Optional UTC clock for deterministic testing.</param>
    /// <param name="dailyCapFilePath">Optional file path for persisting daily caps across restarts.</param>
    public FunLuckyModeService(Func<DateTimeOffset>? utcNow = null, string? dailyCapFilePath = null, TimeZoneInfo? timeZone = null)
    {
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._timeZone = timeZone is not null ? () => timeZone : HostSettings.CurrentTimeZone;
        this._dailyCapFilePath = string.IsNullOrWhiteSpace(dailyCapFilePath) ? null : dailyCapFilePath;
        this.LoadDailyCaps();
    }

    /// <summary>Returns the stable account-ID cap key for <paramref name="player"/> (never character name).</summary>
    /// <param name="player">The player.</param>
    /// <returns>The stable account-ID key.</returns>
    public static string ResolveAccountCapKey(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Account is { } acc)
        {
            var id = acc.GetId();
            if (id != Guid.Empty)
            {
                return $"acc:{id:N}";
            }

            if (!string.IsNullOrWhiteSpace(acc.LoginName))
            {
                return $"login:{acc.LoginName.Trim().ToUpperInvariant()}";
            }
        }

        return player.Id != 0 ? $"player:{player.Id}" : "unknown";
    }

    /// <summary>Returns whether <paramref name="seasonKey"/> supports Fun / Lucky x2 Mode (<c>classic</c>, <c>s6</c>, or <c>s9</c>).</summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <returns><see langword="true"/> for <c>classic</c>, <c>s6</c>, or <c>s9</c>; <see langword="false"/> for <c>arena</c> or unknown.</returns>
    public static bool IsSupportedSeason(string? seasonKey)
    {
        if (string.IsNullOrWhiteSpace(seasonKey))
        {
            return false;
        }

        var trimmed = seasonKey.Trim();
        return string.Equals(trimmed, "classic", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "s6", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "s9", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Determines whether the hub leaves the fun mode to the host (see <see cref="HostChoiceFeatures"/>).</summary>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <returns><see langword="true"/>, unless the hub closed the switch or blocked this host.</returns>
    public static bool IsHubSwitchEnabled(EffectiveFeaturePolicyState policy)
        => HostChoiceFeatures.IsOpen(HubSwitchKey, policy);

    /// <summary>Evaluates the 2-layer fail-closed gate (<c>SupportedSeason &amp;&amp; Hub ON &amp;&amp; Host ON</c>).</summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host configuration.</param>
    /// <returns><see langword="true"/> only when all gates pass.</returns>
    public static bool IsEnabled(string? seasonKey, EffectiveFeaturePolicyState policy, FunLuckyModeConfig? config)
        => IsSupportedSeason(seasonKey)
           && config is { Enabled: true }
           && IsHubSwitchEnabled(policy);

    /// <summary>
    /// Classic 0.97d Purity Guard: verifies that <paramref name="item"/> conforms to Classic 0.97d
    /// item group, index, and option bounds when running on <c>classic</c>.
    /// </summary>
    /// <param name="item">The candidate item.</param>
    /// <param name="seasonKey">Target season key.</param>
    /// <returns><see langword="true"/> if allowed for <paramref name="seasonKey"/>.</returns>
    public static bool IsItemAllowedForSeason(Item? item, string? seasonKey)
    {
        if (item?.Definition is null)
        {
            return false;
        }

        if (!string.Equals(seasonKey?.Trim(), "classic", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if ((item.ItemSetGroups?.Count ?? 0) > 0 || item.SocketCount > 0)
        {
            return false;
        }

        var group = item.Definition.Group;
        var number = item.Definition.Number;
        if (group == 12 && number >= 36)
        {
            return false;
        }

        if (group == 13 && number >= 30)
        {
            return false;
        }

        if (group == 14 && number >= 31)
        {
            return false;
        }

        return group is >= 0 and <= 15;
    }

    /// <summary>Gets the current host-local calendar date using the service clock and host time zone.</summary>
    /// <param name="timeZone">Optional explicit host time zone; defaults to <see cref="HostSettings.CurrentTimeZone"/>.</param>
    /// <returns>The host-local <see cref="DateOnly"/>.</returns>
    public DateOnly GetCurrentLocalDate(TimeZoneInfo? timeZone = null) => GetSydneyDate(this._utcNow(), timeZone ?? this._timeZone());

    /// <summary>Returns the host's local calendar date for daily cap bucketing (method name retained for compatibility).</summary>
    /// <param name="utcNow">UTC timestamp.</param>
    /// <param name="timeZone">Optional explicit host time zone; defaults to <see cref="HostSettings.CurrentTimeZone"/>.</param>
    /// <returns>The <see cref="DateOnly"/> in the host's time zone.</returns>
    public static DateOnly GetSydneyDate(DateTimeOffset utcNow, TimeZoneInfo? timeZone = null)
    {
        var local = TimeZoneInfo.ConvertTime(utcNow, timeZone ?? HostSettings.CurrentTimeZone());
        return DateOnly.FromDateTime(local.DateTime);
    }

    /// <summary>
    /// Attempts a Lucky x2 bonus clone roll on Box open, Chaos Mix success, or Jewel drop.
    /// Hard-clamped to 0..25%, never stacks past 1 bonus copy, assigns a fresh unique <see cref="Guid"/> serial,
    /// attaches <c>FunCloneTag</c>, and writes an Admin audit entry.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host Fun / Lucky x2 configuration.</param>
    /// <param name="trigger">Trigger source (BoxOpen, ChaosMixSuccess, JewelDrop).</param>
    /// <param name="sourceItem">The source item that was won/mixed/dropped.</param>
    /// <param name="rollPercent">Deterministic roll in <c>[0, 99]</c>.</param>
    /// <param name="actorName">Optional actor/player name for audit logging.</param>
    /// <returns>A <see cref="LuckyDoubleResult"/> describing whether a clone was granted.</returns>
    public LuckyDoubleResult TryRollLuckyDouble(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        FunLuckyModeConfig? config,
        LuckyDoubleTrigger trigger,
        Item? sourceItem,
        int rollPercent,
        string actorName = "system")
    {
        if (!IsEnabled(seasonKey, policy, config))
        {
            return new LuckyDoubleResult(false, null, "disabled");
        }

        if (sourceItem is null)
        {
            return new LuckyDoubleResult(false, null, "missing_item");
        }

        if (FunCloneTag.IsFunClone(sourceItem))
        {
            return new LuckyDoubleResult(false, null, "no_stacking");
        }

        if (!IsItemAllowedForSeason(sourceItem, seasonKey))
        {
            return new LuckyDoubleResult(false, null, "classic_purity_blocked");
        }

        var clampedChance = Math.Clamp(config!.LuckyDoubleChancePercent, 0, MaxLuckyDoubleChancePercent);
        if (clampedChance <= 0 || rollPercent < 0 || rollPercent >= clampedChance)
        {
            return new LuckyDoubleResult(false, null, "roll_missed");
        }

        var cloned = CloneWithFreshSerial(sourceItem);
        var now = this._utcNow();
        FunCloneTag.Register(
            cloned.Serial!.Value,
            config.BindFunClonesToAccount,
            $"LuckyX2:{trigger}",
            actorName,
            $"Lucky x2 ({trigger})",
            now);

        this.RecordAudit(new FunModeAuditEntry(
            "LuckyX2",
            seasonKey!.Trim(),
            string.IsNullOrWhiteSpace(actorName) ? "system" : actorName.Trim(),
            DescribeItem(cloned),
            1,
            null,
            now));

        return new LuckyDoubleResult(true, cloned, "granted");
    }

    /// <summary>
    /// Executes the GM-only <c>/dup</c> command with strict role guard, per-GM daily cap (<c>Australia/Sydney</c>),
    /// Classic 0.97d purity guard, fresh unique serials, <c>FunCloneTag</c>, and Admin audit logging.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host Fun / Lucky x2 configuration.</param>
    /// <param name="isAuthorizedGmOrAdmin">Whether the caller has an authorized GM or Admin role.</param>
    /// <param name="gmActorName">The GM actor name.</param>
    /// <param name="sourceItem">The item to clone.</param>
    /// <param name="quantity">Number of clones requested (&gt;= 1).</param>
    /// <returns>A <see cref="GmDupResult"/>.</returns>
    public GmDupResult TryGmDup(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        FunLuckyModeConfig? config,
        bool isAuthorizedGmOrAdmin,
        string gmActorName,
        Item? sourceItem,
        int quantity = 1,
        bool reserveCap = true)
    {
        if (!IsEnabled(seasonKey, policy, config) || !config!.GmCloneCommandEnabled)
        {
            return new GmDupResult(false, Array.Empty<Item>(), 0, "disabled");
        }

        if (!isAuthorizedGmOrAdmin)
        {
            return new GmDupResult(false, Array.Empty<Item>(), 0, "forbidden");
        }

        if (sourceItem is null || quantity <= 0)
        {
            return new GmDupResult(false, Array.Empty<Item>(), 0, "invalid_request");
        }

        if (!IsItemAllowedForSeason(sourceItem, seasonKey))
        {
            return new GmDupResult(false, Array.Empty<Item>(), 0, "classic_purity_blocked");
        }

        var actor = string.IsNullOrWhiteSpace(gmActorName) ? "gm" : gmActorName.Trim();
        var dailyCap = Math.Clamp(config.MaxDailyGmClones, 1, MaxDailyGmClonesCap);
        var now = this._utcNow();
        var sydneyDate = GetSydneyDate(now, this._timeZone());
        var key = (actor.ToUpperInvariant(), sydneyDate);

        int newUsed;
        bool rejected;
        int currentUsed;
        lock (this._dailyCapLock)
        {
            currentUsed = this._dailyGmCounts.GetOrAdd(key, 0);
            if (currentUsed + quantity > dailyCap)
            {
                rejected = true;
                newUsed = currentUsed;
            }
            else
            {
                rejected = false;
                if (reserveCap)
                {
                    newUsed = this._dailyGmCounts.AddOrUpdate(key, quantity, (_, existing) => existing + quantity);
                    this.SaveDailyCaps();
                }
                else
                {
                    newUsed = currentUsed + quantity;
                }
            }
        }

        if (rejected)
        {
            var remaining = Math.Max(0, dailyCap - currentUsed);
            this.RecordAudit(new FunModeAuditEntry(
                "GmDupRejected",
                seasonKey!.Trim(),
                actor,
                DescribeItem(sourceItem),
                quantity,
                remaining,
                now));
            return new GmDupResult(false, Array.Empty<Item>(), remaining, "daily_cap_exceeded");
        }

        var remainingAfter = Math.Max(0, dailyCap - newUsed);

        var clones = new List<Item>(quantity);
        for (var i = 0; i < quantity; i++)
        {
            var cloned = CloneWithFreshSerial(sourceItem);
            FunCloneTag.Register(
                cloned.Serial!.Value,
                config.BindFunClonesToAccount,
                "GmDup",
                actor,
                $"GM /dup by {actor}",
                now);
            clones.Add(cloned);
        }

        this.RecordAudit(new FunModeAuditEntry(
            "GmDup",
            seasonKey!.Trim(),
            actor,
            DescribeItem(sourceItem),
            quantity,
            remainingAfter,
            now));

        return new GmDupResult(true, clones, remainingAfter, "granted");
    }

    /// <summary>
    /// Step 1 of the nostalgic Vault/Chaos Machine dupe ritual: records when a player places an eligible item
    /// into Vault or Chaos Machine.
    /// </summary>
    /// <param name="playerKey">Unique player identifier/name.</param>
    /// <param name="source">Vault or Chaos Machine.</param>
    /// <param name="sourceItem">The item placed.</param>
    public void BeginVaultChaosRitual(string playerKey, VaultOrChaosRitualSource source, Item? sourceItem)
    {
        if (string.IsNullOrWhiteSpace(playerKey) || sourceItem is null)
        {
            return;
        }

        var normalized = playerKey.Trim();
        this._pendingRituals[normalized] = new PendingRitualState(source, sourceItem, this._utcNow(), false, null);
    }

    /// <summary>
    /// Step 2 of the nostalgic Vault/Chaos Machine dupe ritual: records the close/cancel action.
    /// If closed within <c>&lt;= 2 seconds</c>, marks the ritual ready for immediate re-open/move completion;
    /// if <c>&gt; 2 seconds</c>, clears the ritual fail-closed.
    /// </summary>
    /// <param name="playerKey">Unique player identifier/name.</param>
    /// <returns><see langword="true"/> if closed within the 2-second window; otherwise <see langword="false"/>.</returns>
    public bool CloseOrCancelVaultChaosRitual(string playerKey)
    {
        if (string.IsNullOrWhiteSpace(playerKey))
        {
            return false;
        }

        var normalized = playerKey.Trim();
        if (!this._pendingRituals.TryGetValue(normalized, out var state))
        {
            return false;
        }

        var now = this._utcNow();
        if (now - state.StartedAtUtc > NostalgicRitualWindow)
        {
            this._pendingRituals.TryRemove(normalized, out _);
            return false;
        }

        this._pendingRituals[normalized] = state with { ClosedWithinWindow = true, ClosedAtUtc = now };
        return true;
    }

    /// <summary>
    /// Step 3 of the nostalgic Vault/Chaos Machine dupe ritual: completes on immediate re-open or move.
    /// Grants a clean duplicate with a fresh unique <see cref="Guid"/> serial and <c>FunCloneTag</c>
    /// only when Hub &amp; Host switches are ON, close occurred within &lt;= 2s, Classic 0.97d bounds hold,
    /// and the per-player daily cap (1..20, default 3) is not exceeded.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host Fun / Lucky x2 configuration.</param>
    /// <param name="playerKey">Unique player identifier/name.</param>
    /// <param name="source">Vault or Chaos Machine.</param>
    /// <returns>A <see cref="LuckyDoubleResult"/> describing whether a duplicate was granted.</returns>
    public LuckyDoubleResult CompleteVaultChaosRitual(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        FunLuckyModeConfig? config,
        string playerKey,
        VaultOrChaosRitualSource source,
        bool reserveCap = true,
        TimeZoneInfo? timeZone = null)
    {
        if (string.IsNullOrWhiteSpace(playerKey))
        {
            return new LuckyDoubleResult(false, null, "invalid_player");
        }

        var normalized = playerKey.Trim();
        if (!this._pendingRituals.TryRemove(normalized, out var state))
        {
            return new LuckyDoubleResult(false, null, "ritual_not_started");
        }

        if (!IsEnabled(seasonKey, policy, config) || !config!.NostalgicVaultChaosRitualEnabled)
        {
            return new LuckyDoubleResult(false, null, "disabled");
        }

        if (state.Source != source || !state.ClosedWithinWindow || state.ClosedAtUtc is null)
        {
            return new LuckyDoubleResult(false, null, "ritual_incomplete");
        }

        var now = this._utcNow();
        if (state.ClosedAtUtc.Value - state.StartedAtUtc > NostalgicRitualWindow
            || now - state.ClosedAtUtc.Value > NostalgicRitualWindow)
        {
            return new LuckyDoubleResult(false, null, "ritual_window_expired");
        }

        if (FunCloneTag.IsFunClone(state.SourceItem))
        {
            return new LuckyDoubleResult(false, null, "no_stacking");
        }

        if (!IsItemAllowedForSeason(state.SourceItem, seasonKey))
        {
            return new LuckyDoubleResult(false, null, "classic_purity_blocked");
        }

        var dailyCap = Math.Clamp(config.MaxDailyRitualClonesPerPlayer, 1, MaxDailyRitualClonesCap);
        var sydneyDate = GetSydneyDate(now, timeZone ?? this._timeZone());
        var capKey = (normalized.ToUpperInvariant(), sydneyDate);
        int newUsed;
        bool rejected;
        lock (this._dailyCapLock)
        {
            var used = this._dailyRitualCounts.GetOrAdd(capKey, 0);
            if (used >= dailyCap)
            {
                rejected = true;
                newUsed = used;
            }
            else
            {
                rejected = false;
                if (reserveCap)
                {
                    newUsed = this._dailyRitualCounts.AddOrUpdate(capKey, 1, (_, existing) => existing + 1);
                    this.SaveDailyCaps();
                }
                else
                {
                    newUsed = used + 1;
                }
            }
        }

        if (rejected)
        {
            this.RecordAudit(new FunModeAuditEntry(
                "VaultChaosRitualRejected",
                seasonKey!.Trim(),
                normalized,
                DescribeItem(state.SourceItem),
                1,
                0,
                now));
            return new LuckyDoubleResult(false, null, "daily_cap_exceeded");
        }

        var remaining = Math.Max(0, dailyCap - newUsed);

        var cloned = CloneWithFreshSerial(state.SourceItem);
        FunCloneTag.Register(
            cloned.Serial!.Value,
            config.BindFunClonesToAccount,
            $"Ritual:{source}",
            normalized,
            $"Nostalgic {source} <= 2s ritual",
            now);

        this.RecordAudit(new FunModeAuditEntry(
            "VaultChaosRitual",
            seasonKey!.Trim(),
            normalized,
            DescribeItem(cloned),
            1,
            remaining,
            now));

        return new LuckyDoubleResult(true, cloned, "granted", reserveCap ? sydneyDate : null);
    }

    /// <summary>Commits GM <c>/dup</c> daily count after the cloned item(s) have been saved.</summary>
    /// <param name="gmActorName">The GM actor/account key.</param>
    /// <param name="quantity">Quantity saved.</param>
    public void CommitGmDupCount(string gmActorName, int quantity = 1)
    {
        if (quantity <= 0)
        {
            return;
        }

        var actor = string.IsNullOrWhiteSpace(gmActorName) ? "gm" : gmActorName.Trim();
        var key = (actor.ToUpperInvariant(), GetSydneyDate(this._utcNow(), this._timeZone()));
        lock (this._dailyCapLock)
        {
            this._dailyGmCounts.AddOrUpdate(key, quantity, (_, existing) => existing + quantity);
            this.SaveDailyCaps();
        }
    }

    /// <summary>Releases previously reserved GM <c>/dup</c> daily cap count when saving is certainly known not to have happened.</summary>
    /// <param name="gmActorName">The GM actor/account key.</param>
    /// <param name="quantity">The number of reserved uses to refund.</param>
    /// <param name="reservedDate">Optional date captured when the slot was reserved (handles midnight rollover).</param>
    public void ReleaseGmDupCount(string gmActorName, int quantity = 1, DateOnly? reservedDate = null)
    {
        if (quantity <= 0)
        {
            return;
        }

        var actor = string.IsNullOrWhiteSpace(gmActorName) ? "gm" : gmActorName.Trim();
        var key = (actor.ToUpperInvariant(), reservedDate ?? GetSydneyDate(this._utcNow(), this._timeZone()));
        lock (this._dailyCapLock)
        {
            this._dailyGmCounts.AddOrUpdate(key, 0, (_, existing) => Math.Max(0, existing - quantity));
            this.SaveDailyCaps();
        }
    }

    /// <summary>Commits a player Vault/Chaos ritual daily count after the cloned item has been saved.</summary>
    /// <param name="playerKey">The player/account key.</param>
    public void CommitRitualCount(string playerKey)
    {
        if (string.IsNullOrWhiteSpace(playerKey))
        {
            return;
        }

        var key = (playerKey.Trim().ToUpperInvariant(), GetSydneyDate(this._utcNow(), this._timeZone()));
        this._dailyRitualCounts.AddOrUpdate(key, 1, (_, existing) => existing + 1);
        this.SaveDailyCaps();
    }

    /// <summary>Rolls back a reserved vault/chaos ritual daily count when adding to bag or saving fails cleanly.</summary>
    /// <param name="playerKey">Player/account key.</param>
    /// <param name="quantity">Number of slots to release.</param>
    /// <param name="reservedDate">Host-local date captured before the save attempt, so midnight rollover never refunds the wrong day.</param>
    public void ReleaseRitualCount(string playerKey, int quantity = 1, DateOnly? reservedDate = null)
    {
        if (quantity <= 0 || string.IsNullOrWhiteSpace(playerKey))
        {
            return;
        }

        var key = (playerKey.Trim().ToUpperInvariant(), reservedDate ?? GetSydneyDate(this._utcNow(), this._timeZone()));
        lock (this._dailyCapLock)
        {
            this._dailyRitualCounts.AddOrUpdate(key, 0, (_, existing) => Math.Max(0, existing - quantity));
            this.SaveDailyCaps();
        }
    }

    /// <summary>Rolls back a GM <c>/dup</c> daily count when adding to bag or saving fails.</summary>
    /// <param name="gmActorName">The GM actor name.</param>
    /// <param name="quantity">Quantity to roll back.</param>
    public void RollbackGmDupCount(string gmActorName, int quantity = 1)
    {
        if (quantity <= 0)
        {
            return;
        }

        var actor = string.IsNullOrWhiteSpace(gmActorName) ? "gm" : gmActorName.Trim();
        var key = (actor.ToUpperInvariant(), GetSydneyDate(this._utcNow(), this._timeZone()));
        this._dailyGmCounts.AddOrUpdate(key, 0, (_, existing) => Math.Max(0, existing - quantity));
        this.SaveDailyCaps();
    }

    /// <summary>Rolls back a player Vault/Chaos ritual daily count when adding to bag or saving fails.</summary>
    /// <param name="playerKey">The player key.</param>
    public void RollbackRitualCount(string playerKey)
    {
        if (string.IsNullOrWhiteSpace(playerKey))
        {
            return;
        }

        var key = (playerKey.Trim().ToUpperInvariant(), GetSydneyDate(this._utcNow(), this._timeZone()));
        this._dailyRitualCounts.AddOrUpdate(key, 0, (_, existing) => Math.Max(0, existing - 1));
        this.SaveDailyCaps();
    }

    /// <summary>
    /// Adds a <c>[Fun/Clone]</c> item into <paramref name="player"/>'s bag and saves in the player's own save turn.
    /// If the bag has no room or the save fails, removes/detaches the copy, shows a localized message, and returns <see langword="false"/>.
    /// </summary>
    public static async ValueTask<bool> TryAddFunCloneToInventoryAndSaveAsync(
        Player player,
        Item clone,
        Func<ValueTask<bool>>? saveOverride = null)
    {
        return await TryAddFunCloneToInventoryAndSaveOutcomeAsync(player, clone, saveOverride).ConfigureAwait(false)
            == FunCloneSaveOutcome.Saved;
    }

    /// <summary>
    /// Adds a <c>[Fun/Clone]</c> item into <paramref name="player"/>'s bag and saves, returning a tri-state outcome so callers
    /// refund reserved daily cap slots only on <see cref="FunCloneSaveOutcome.CertainNotSaved"/>.
    /// </summary>
    public static async ValueTask<FunCloneSaveOutcome> TryAddFunCloneToInventoryAndSaveOutcomeAsync(
        Player player,
        Item clone,
        Func<ValueTask<bool>>? saveOverride = null)
    {
        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            if (player.BackupInventory is not null || player.TemporaryStorage?.Items.Any() is true)
            {
                await player.ShowBlueMessageAsync(isVi
                    ? "Không thể nhận bản sao [Vui/Bản sao] khi đang mở giao dịch hoặc máy Chaos."
                    : "Cannot receive [Fun/Clone] copy while a trade or crafting machine is open.").ConfigureAwait(false);
                return FunCloneSaveOutcome.CertainNotSaved;
            }

            if (player.Inventory is not { } inventory || inventory.CheckInvSpace(clone) is not { } slot)
            {
                await player.ShowBlueMessageAsync(isVi
                    ? "Túi đồ không đủ chỗ trống để nhận bản sao [Vui/Bản sao]."
                    : "Your bag has no room for the [Fun/Clone] copy.").ConfigureAwait(false);
                return FunCloneSaveOutcome.CertainNotSaved;
            }

            var persistent = clone is TemporaryItem temp
                ? temp.MakePersistent(player.PersistenceContext)
                : clone;
            if (!await inventory.AddItemAsync(slot, persistent).ConfigureAwait(false))
            {
                player.PersistenceContext.Detach(persistent);
                await player.ShowBlueMessageAsync(isVi
                    ? "Túi đồ đã thay đổi trước khi thêm bản sao [Vui/Bản sao]."
                    : "Your bag changed before the [Fun/Clone] copy could be added.").ConfigureAwait(false);
                return FunCloneSaveOutcome.CertainNotSaved;
            }

            var saved = false;
            var conflict = false;
            try
            {
                saved = saveOverride is not null
                    ? await saveOverride().ConfigureAwait(false)
                    : await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (HNMO.Persistence.PersistenceConflictException ex)
            {
                player.Logger.LogWarning(ex, "Persistence conflict saving [Fun/Clone] item for {Player}.", player);
                conflict = true;
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Uncertain failure saving [Fun/Clone] item for {Player}; disconnecting without save.", player);
                player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                if (ex is OperationCanceledException)
                {
                    throw;
                }

                return FunCloneSaveOutcome.UncertainSaveFailure;
            }

            if (!saved)
            {
                if (!conflict)
                {
                    player.Logger.LogError("Saving [Fun/Clone] item returned false for {Player}; disconnecting without save.", player);
                    player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                    return FunCloneSaveOutcome.UncertainSaveFailure;
                }

                await inventory.RemoveItemAsync(persistent).ConfigureAwait(false);
                player.PersistenceContext.Detach(persistent);
                await player.ShowBlueMessageAsync(isVi
                    ? "Lưu dữ liệu thất bại; không có bản sao nào được tạo."
                    : "Saving failed; no [Fun/Clone] copy was kept.").ConfigureAwait(false);
                return FunCloneSaveOutcome.CertainNotSaved;
            }

            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(persistent)).ConfigureAwait(false);
            var badge = FunCloneTag.GetTooltipBadge(persistent, isVi) ?? (isVi ? FunCloneTag.TooltipVi : FunCloneTag.TooltipEn);
            await player.ShowBlueMessageAsync(isVi
                ? $"Đã nhận bản sao {badge}."
                : $"Received {badge} copy.").ConfigureAwait(false);
            return FunCloneSaveOutcome.Saved;
        }).ConfigureAwait(false);
    }

    private static string ResolveDefaultDailyCapPath()
    {
        var dir = Path.GetDirectoryName(QuirksAndFunSettingsStore.ResolveDefaultSettingsPath()) ?? AppContext.BaseDirectory;
        return Path.Combine(dir, "fun-lucky-daily-counts.json");
    }

    private void LoadDailyCaps()
    {
        if (string.IsNullOrWhiteSpace(this._dailyCapFilePath) || !File.Exists(this._dailyCapFilePath))
        {
            return;
        }

        lock (this._dailyCapGate)
        {
            try
            {
                var json = File.ReadAllText(this._dailyCapFilePath);
                var doc = JsonSerializer.Deserialize<DailyCapPersistenceDoc>(json);
                if (doc is null)
                {
                    return;
                }

                foreach (var (k, v) in doc.GmCounts)
                {
                    if (TryParseCapKey(k, out var parsed) && v > 0)
                    {
                        this._dailyGmCounts[parsed] = v;
                    }
                }

                foreach (var (k, v) in doc.RitualCounts)
                {
                    if (TryParseCapKey(k, out var parsed) && v > 0)
                    {
                        this._dailyRitualCounts[parsed] = v;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"FunLuckyModeService daily cap I/O failed for '{this._dailyCapFilePath}': {ex}");
            }
        }
    }

    private void SaveDailyCaps()
    {
        if (string.IsNullOrWhiteSpace(this._dailyCapFilePath))
        {
            return;
        }

        lock (this._dailyCapGate)
        {
            try
            {
                var dir = Path.GetDirectoryName(this._dailyCapFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var doc = new DailyCapPersistenceDoc
                {
                    GmCounts = this._dailyGmCounts.ToDictionary(
                        kv => $"{kv.Key.Actor}|{kv.Key.SydneyDate:yyyy-MM-dd}",
                        kv => kv.Value),
                    RitualCounts = this._dailyRitualCounts.ToDictionary(
                        kv => $"{kv.Key.PlayerKey}|{kv.Key.SydneyDate:yyyy-MM-dd}",
                        kv => kv.Value),
                };

                var tempPath = $"{this._dailyCapFilePath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(tempPath, JsonSerializer.Serialize(doc));
                File.Move(tempPath, this._dailyCapFilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"FunLuckyModeService daily cap I/O failed for '{this._dailyCapFilePath}': {ex}");
            }
        }
    }

    private static bool TryParseCapKey(string raw, out (string Key, DateOnly Date) parsed)
    {
        parsed = default;
        var sep = raw.LastIndexOf('|');
        if (sep <= 0 || sep >= raw.Length - 1)
        {
            return false;
        }

        if (!DateOnly.TryParseExact(raw[(sep + 1)..], "yyyy-MM-dd", out var date))
        {
            return false;
        }

        parsed = (raw[..sep], date);
        return true;
    }

    private sealed class DailyCapPersistenceDoc
    {
        [JsonPropertyName("GmCounts")]
        public Dictionary<string, int> GmCounts { get; set; } = new();

        [JsonPropertyName("RitualCounts")]
        public Dictionary<string, int> RitualCounts { get; set; } = new();
    }

    /// <summary>Records a structured audit entry.</summary>
    /// <param name="entry">The audit entry to record.</param>
    public void RecordAudit(FunModeAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        this._auditLog.Enqueue(entry);
    }

    /// <summary>Returns a snapshot of all recorded Admin audit entries.</summary>
    /// <returns>The audit entries in chronological order.</returns>
    public IReadOnlyList<FunModeAuditEntry> GetAuditLog() => this._auditLog.ToArray();

    private static Item CloneWithFreshSerial(Item source)
    {
        // A temporary item becomes a saved one when a player picks it up.
        var clone = new TemporaryItem
        {
            Serial = Guid.NewGuid(),
            Definition = source.Definition,
            Level = source.Level,
            Durability = source.Durability,
            HasSkill = source.HasSkill,
            SocketCount = source.SocketCount,
            StorePrice = source.StorePrice,
        };

        if (source.ItemOptions is not null)
        {
            foreach (var opt in source.ItemOptions)
            {
                clone.ItemOptions.Add(new ItemOptionLink { ItemOption = opt.ItemOption, Level = opt.Level, Index = opt.Index });
            }
        }

        if (source.ItemSetGroups is not null)
        {
            foreach (var setGroup in source.ItemSetGroups)
            {
                clone.ItemSetGroups.Add(setGroup);
            }
        }

        return clone;
    }

    private static string DescribeItem(Item item)
        => item.Definition is not null
            ? $"{item.Definition.Group}:{item.Definition.Number} +{item.Level}"
            : $"Item +{item.Level}";

    private sealed record PendingRitualState(
        VaultOrChaosRitualSource Source,
        Item SourceItem,
        DateTimeOffset StartedAtUtc,
        bool ClosedWithinWindow,
        DateTimeOffset? ClosedAtUtc);
}

/// <summary>
/// Hot-reload domain hook for <see cref="FunLuckyModeConfig"/>, wired into <see cref="ILiveConfigReloadService"/>
/// with atomic <see cref="Volatile"/> snapshot swaps.
/// </summary>
public sealed class FunLuckyModeReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<FunLuckyModeConfig>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="FunLuckyModeReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    /// <param name="domain">Target reload domain (defaults to <see cref="LiveReloadDomain.RatesAndDrops"/>).</param>
    public FunLuckyModeReloadHook(
        Func<string, long, CancellationToken, ValueTask<FunLuckyModeConfig>>? loader = null,
        LiveReloadDomain domain = LiveReloadDomain.RatesAndDrops)
    {
        this._loader = loader ?? (static (_, _, _) => ValueTask.FromResult(FunLuckyModeConfig.CreateDefault()));
        this.Domain = domain;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain { get; }

    /// <summary>Gets the atomic <see cref="Volatile"/> snapshot store per season.</summary>
    public AtomicSnapshotStore<FunLuckyModeSnapshot> Store { get; } = new();

    /// <summary>Gets the active snapshot for <paramref name="seasonKey"/>, or a default all-OFF snapshot.</summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <returns>The active <see cref="FunLuckyModeSnapshot"/>.</returns>
    public FunLuckyModeSnapshot GetActiveOrDefault(string seasonKey)
        => this.Store.GetSnapshot(seasonKey)
           ?? new FunLuckyModeSnapshot(0L, seasonKey ?? string.Empty, FunLuckyModeConfig.CreateDefault());

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var candidate = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (candidate is null)
        {
            throw new InvalidOperationException("FunLuckyModeConfig candidate cannot be null.");
        }

        var normalized = candidate.CloneNormalized();
        if (!FunLuckyModeService.IsSupportedSeason(realmKey))
        {
            normalized.Enabled = false;
            normalized.GmCloneCommandEnabled = false;
        }

        this.Store.Swap(realmKey, new FunLuckyModeSnapshot(revision, realmKey, normalized));
    }
}
