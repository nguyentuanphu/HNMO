// <copyright file="S6S9QuirksEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.SeasonRules;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.LiveReload;
using HNMO.Integrity;
using HNMO.Interfaces.LiveReload;
using HNMO.Security.Core;

/// <summary>
/// Immutable hot-reload snapshot of <see cref="S6S9QuirksConfig"/> bound to a monotonic revision.
/// </summary>
/// <param name="Revision">The monotonic hot-reload revision.</param>
/// <param name="SeasonKey">The target season key (<c>s6</c> or <c>s9</c>).</param>
/// <param name="Config">The validated S6/S9 quirks configuration.</param>
public sealed record S6S9QuirksSnapshot(
    long Revision,
    string SeasonKey,
    S6S9QuirksConfig Config);

/// <summary>
/// Evaluates the 2-layer fail-closed gate (<c>(Season == "s6" || Season == "s9") &amp;&amp; Hub ON &amp;&amp; Host[Season] ON</c>)
/// for all 10 Season 6.3 and Season 9 quirks and custom rules, strictly isolating Classic 0.97d and Arena.
/// </summary>
public static class S6S9QuirksEvaluator
{
    /// <summary>Hub owner master switch key for S6.3 / S9 quirks and custom rules (DEFAULT OFF).</summary>
    public const string HubSwitchKey = "s6_s9_quirks_and_rules";

    /// <summary>Modern Mana Shield reduction cap (50%).</summary>
    public const float ModernManaShieldCap = 0.50f;

    /// <summary>Finite upper sanity bound for uncapped Mana Shield reduction (95%, strictly below 100%).</summary>
    public const float UncappedManaShieldSanityMax = 0.95f;

    /// <summary>Modern Swell Life multiplier cap (e.g. 200% bonus).</summary>
    public const double ModernSwellLifeCap = 2.0d;

    /// <summary>Finite upper sanity bound for Swell Life HP (<c>int.MaxValue / 2</c>).</summary>
    public const int SwellLifeHpSanityMax = int.MaxValue / 2;

    /// <summary>Minimum bounded Reflect hit-recoil interval to prevent permanent stunlock / packet flood.</summary>
    public static readonly TimeSpan MinReflectRecoilInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Maximum allowed socket slots when combining Excellent + Socket.</summary>
    public const int MaxSocketSlots = 5;

    /// <summary>Standard Season 9 Pentagram trade limit before <c>PentagramUnlimitedTrades</c>.</summary>
    public const int StandardPentagramMaxTrades = 5;

    /// <summary>Minimum safe animation cadence in ticks/ms for agility-breakpoint simulation.</summary>
    public const int MinSafeCadenceTicks = 1;

    /// <summary>Maximum safe animation cadence in ticks/ms for agility-breakpoint simulation.</summary>
    public const int MaxSafeCadenceTicks = 1000;

    /// <summary>Returns whether <paramref name="seasonKey"/> is <c>s6</c> or <c>s9</c>.</summary>
    /// <param name="seasonKey">The season key.</param>
    /// <returns><see langword="true"/> only for <c>s6</c> or <c>s9</c>; <see langword="false"/> for <c>classic</c>, <c>arena</c>, or unknown.</returns>
    public static bool IsS6OrS9Season(string? seasonKey)
    {
        if (string.IsNullOrWhiteSpace(seasonKey))
        {
            return false;
        }

        var trimmed = seasonKey.Trim();
        return string.Equals(trimmed, "s6", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "s9", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns whether <paramref name="seasonKey"/> is strictly <c>s9</c>.</summary>
    /// <param name="seasonKey">The season key.</param>
    /// <returns><see langword="true"/> only for <c>s9</c>.</returns>
    public static bool IsSeasonNine(string? seasonKey)
        => string.Equals(seasonKey?.Trim(), "s9", StringComparison.OrdinalIgnoreCase);

    /// <summary>Determines whether the hub leaves the S6.3 / S9 quirks to the host (see <see cref="HostChoiceFeatures"/>).</summary>
    /// <param name="policy">Evaluated Hub feature policy state.</param>
    /// <returns><see langword="true"/>, unless the hub closed the switch or blocked this host.</returns>
    public static bool IsHubSwitchEnabled(EffectiveFeaturePolicyState policy)
        => HostChoiceFeatures.IsOpen(HubSwitchKey, policy);

    /// <summary>Gets the normalized season key of the running server process.</summary>
    public static string CurrentSeasonKey =>
        HNMO.Interfaces.HnmoSeasonInstance.IsArena ? HNMO.Interfaces.HnmoSeasonInstance.Arena
        : HNMO.Interfaces.HnmoSeasonInstance.IsClassic ? HNMO.Interfaces.HnmoSeasonInstance.Classic
        : HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine ? HNMO.Interfaces.HnmoSeasonInstance.SeasonNine
        : HNMO.Interfaces.HnmoSeasonInstance.SeasonSix;

    /// <summary>Evaluates a toggle against the active process policy and host configuration.</summary>
    /// <param name="selector">Toggle selector.</param>
    /// <param name="seasonKey">Optional season key override.</param>
    /// <returns><see langword="true"/> only when S6/S9, Hub, and Host all enable the toggle.</returns>
    public static bool IsCurrentToggleActive(Func<S6S9QuirksConfig, bool> selector, string? seasonKey = null)
        => IsToggleActive(
            seasonKey ?? CurrentSeasonKey,
            DeveloperHub.EvaluateFeaturePolicy(),
            LiveReload.QuirksAndFunSettingsStore.Load().S6S9Quirks,
            selector);

    /// <summary>
    /// Evaluates whether a scoped toggle is active:
    /// <c>(Season == "s6" || Season == "s9") &amp;&amp; Hub ON &amp;&amp; Host ON</c>.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host season configuration.</param>
    /// <param name="selector">Toggle selector.</param>
    /// <returns><see langword="true"/> only when all gates pass.</returns>
    public static bool IsToggleActive(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        Func<S6S9QuirksConfig, bool> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        if (!IsS6OrS9Season(seasonKey) || config is null || !IsHubSwitchEnabled(policy))
        {
            return false;
        }

        return selector(config);
    }

    /// <summary>
    /// T01: Evaluates DW Mana Shield damage reduction with finite sanity bound (&lt; 100%).
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="rawReduction">Raw damage reduction ratio.</param>
    /// <returns>Clamped finite reduction ratio.</returns>
    public static float EvaluateManaShieldReduction(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        float rawReduction)
    {
        if (!float.IsFinite(rawReduction) || rawReduction <= 0f)
        {
            return 0f;
        }

        var uncapped = IsToggleActive(seasonKey, policy, config, static c => c.LegacyManaShieldAndSwellLifeUncapped);
        var cap = uncapped ? UncappedManaShieldSanityMax : ModernManaShieldCap;
        return Math.Clamp(rawReduction, 0f, cap);
    }

    /// <summary>
    /// T01: Evaluates DK Swell Life total HP with finite sanity clamp (<c>&lt;= int.MaxValue / 2</c>, no NaN/overflow).
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="baseHp">Base max HP (&gt;= 1).</param>
    /// <param name="rawBonusMultiplier">Raw Swell Life bonus multiplier (e.g. 3.5 for +350%).</param>
    /// <returns>Safe bounded total HP.</returns>
    public static int EvaluateSwellLifeTotalHp(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        int baseHp,
        double rawBonusMultiplier)
    {
        var safeBase = Math.Clamp(baseHp, 1, SwellLifeHpSanityMax);
        if (!double.IsFinite(rawBonusMultiplier) || rawBonusMultiplier <= 0d)
        {
            return safeBase;
        }

        var uncapped = IsToggleActive(seasonKey, policy, config, static c => c.LegacyManaShieldAndSwellLifeUncapped);
        var effectiveMultiplier = uncapped ? rawBonusMultiplier : Math.Min(rawBonusMultiplier, ModernSwellLifeCap);
        var scaled = safeBase * (1d + effectiveMultiplier);
        if (!double.IsFinite(scaled) || scaled >= SwellLifeHpSanityMax)
        {
            return SwellLifeHpSanityMax;
        }

        return Math.Clamp((int)scaled, safeBase, SwellLifeHpSanityMax);
    }

    /// <summary>
    /// T02: Evaluates classic S6/S9 agility-breakpoint cadence for DW Evil Spirit (9), DL Fire Scream (78),
    /// Elf Triple Shot (24), and MG Power Slash (56). Bounded &gt;= 1 to guarantee zero infinite loops.
    /// Wearing a Dinorant or Uniria mount (<paramref name="isMountedOnDinorantOrUniria"/>) bypasses the classic
    /// agility animation stall.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="agility">Character agility stat.</param>
    /// <param name="skillNumber">Skill number.</param>
    /// <param name="standardCadenceTicks">Standard baseline cadence in ticks/ms.</param>
    /// <param name="isMountedOnDinorantOrUniria">Whether the character is wearing Dinorant or Uniria to bypass animation stall.</param>
    /// <returns>Safe bounded cadence in ticks/ms.</returns>
    public static int EvaluateAgilityBreakpointCadence(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        int agility,
        short skillNumber,
        int standardCadenceTicks,
        bool isMountedOnDinorantOrUniria = false)
    {
        var safeStandard = Math.Clamp(standardCadenceTicks, MinSafeCadenceTicks, MaxSafeCadenceTicks);
        if (agility < 0 || !IsToggleActive(seasonKey, policy, config, static c => c.LegacyAgilityBreakpoints))
        {
            return safeStandard;
        }

        var delta = skillNumber switch
        {
            9 => agility switch
            {
                >= 5500 and <= 6499 => 3, // Classic S6/S9 Evil Spirit stall band
                >= 8000 => -2,
                _ => 0,
            },
            78 => agility switch
            {
                >= 5000 and <= 5999 => 2, // Classic DL Fire Scream stall band
                >= 7500 => -2,
                _ => 0,
            },
            24 => agility >= 7000 ? -1 : 0, // Elf Triple Shot
            56 => agility >= 6500 ? -1 : 0, // MG Power Slash
            _ => 0,
        };

        if (isMountedOnDinorantOrUniria && delta > 0)
        {
            delta = 0;
        }

        return Math.Clamp(safeStandard + delta, MinSafeCadenceTicks, MaxSafeCadenceTicks);
    }

    /// <summary>
    /// T03: Evaluates whether classic Reflect hit-recoil should trigger, enforcing a bounded recoil interval
    /// to prevent permanent soft-lock or packet flood.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="lastRecoilUtc">Timestamp of the previous recoil.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> if recoil triggers.</returns>
    public static bool ShouldTriggerReflectRecoil(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        DateTimeOffset lastRecoilUtc,
        DateTimeOffset nowUtc)
    {
        if (!IsToggleActive(seasonKey, policy, config, static c => c.LegacyReflectStunlock))
        {
            return false;
        }

        return nowUtc - lastRecoilUtc >= MinReflectRecoilInterval;
    }

    /// <summary>
    /// T04: Evaluates whether DW Teleport PvP / Castle Siege cooldown is bypassed,
    /// while preserving mana cost and walkable/non-safezone destination checks.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="hasRequiredMana">Whether caster has sufficient mana.</param>
    /// <param name="isDestinationValid">Whether destination is walkable and not a blocked safezone.</param>
    /// <returns><see langword="true"/> if cooldown is bypassed and teleport is valid.</returns>
    public static bool CanBypassDwTeleportCooldown(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        bool hasRequiredMana,
        bool isDestinationValid)
    {
        if (!hasRequiredMana || !isDestinationValid)
        {
            return false;
        }

        return IsToggleActive(seasonKey, policy, config, static c => c.LegacyDwTeleportNoCooldown);
    }

    /// <summary>
    /// T05: Evaluates RF Dark Side (263) / Dragon Roar (264) range and Summoner Sleep PvP duration.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="skillNumber">Skill number.</param>
    /// <param name="standardRange">Standard baseline range.</param>
    /// <returns>Effective skill range.</returns>
    public static int EvaluateRfSkillRange(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        short skillNumber,
        int standardRange)
    {
        if (!IsToggleActive(seasonKey, policy, config, static c => c.LegacyRfAndSummonerPvpRules))
        {
            return standardRange;
        }

        return skillNumber switch
        {
            263 => Math.Max(standardRange, 8), // Dark Side classic S6 range
            264 => Math.Max(standardRange, 8), // Dragon Roar classic S6 range
            _ => standardRange,
        };
    }

    /// <summary>
    /// T05: Evaluates Summoner Sleep PvP duration (unreduced when <c>LegacyRfAndSummonerPvpRules</c> is active).
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="standardPvpDuration">Standard reduced PvP Sleep duration.</param>
    /// <param name="unreducedDuration">Full unreduced Sleep duration.</param>
    /// <returns>Effective PvP Sleep duration.</returns>
    public static TimeSpan EvaluateSummonerSleepPvpDuration(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        TimeSpan standardPvpDuration,
        TimeSpan unreducedDuration)
        => IsToggleActive(seasonKey, policy, config, static c => c.LegacyRfAndSummonerPvpRules)
            ? unreducedDuration
            : standardPvpDuration;

    /// <summary>
    /// T06: Evaluates whether Ancient + Excellent options may be rolled/held.
    /// Existing items remain loadable when flipped OFF (<paramref name="isExistingItemLoad"/> = true).
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="isExistingItemLoad">True when loading an existing item; false when rolling/crafting new.</param>
    /// <returns><see langword="true"/> if permitted.</returns>
    public static bool CanUseAncientPlusExcellent(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        bool isExistingItemLoad = false)
        => isExistingItemLoad
           || IsToggleActive(seasonKey, policy, config, static c => c.AllowAncientPlusExcellent);

    /// <summary>
    /// T07: Evaluates whether Excellent + Socket options may be rolled/held, enforcing max 5 sockets.
    /// Existing items remain loadable when flipped OFF.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="socketCount">Number of sockets on the item.</param>
    /// <param name="isExistingItemLoad">True when loading an existing item; false when rolling/crafting new.</param>
    /// <returns><see langword="true"/> if permitted and within max 5 sockets.</returns>
    public static bool CanUseExcellentPlusSocket(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        int socketCount,
        bool isExistingItemLoad = false)
    {
        if (socketCount is < 0 or > MaxSocketSlots)
        {
            return false;
        }

        return isExistingItemLoad
            || IsToggleActive(seasonKey, policy, config, static c => c.AllowExcellentPlusSocket);
    }

    /// <summary>
    /// T08: Evaluates whether Jewel of Harmony crafting/options are allowed on Ancient items,
    /// validating the Harmony option index against the allowed item group bounds.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="harmonyOptionIndex">Harmony option index.</param>
    /// <param name="maxValidOptionIndexForGroup">Maximum valid option index for the target item group.</param>
    /// <returns><see langword="true"/> if permitted and option index is valid.</returns>
    public static bool CanApplyHarmonyOnAncient(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        int harmonyOptionIndex,
        int maxValidOptionIndexForGroup)
    {
        if (harmonyOptionIndex < 0 || harmonyOptionIndex > maxValidOptionIndexForGroup)
        {
            return false;
        }

        return IsToggleActive(seasonKey, policy, config, static c => c.AllowHarmonyOnAncient);
    }

    /// <summary>
    /// T09: Evaluates whether Pentagram unlimited trades is active (<c>s9</c> ONLY; hard-blocked on <c>s6</c>, <c>classic</c>, <c>arena</c>).
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <returns><see langword="true"/> only on <c>s9</c> when Hub and Host enable it.</returns>
    public static bool IsPentagramUnlimitedTradesEnabled(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config)
        => IsSeasonNine(seasonKey)
           && IsToggleActive(seasonKey, policy, config, static c => c.PentagramUnlimitedTrades);

    /// <summary>
    /// T09: Returns whether a Pentagram with <paramref name="currentTradeCount"/> prior trades may be traded.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="currentTradeCount">Current trade count on the Pentagram.</param>
    /// <returns><see langword="true"/> if trade is permitted.</returns>
    public static bool CanTradePentagram(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        int currentTradeCount)
        => currentTradeCount < StandardPentagramMaxTrades
           || IsPentagramUnlimitedTradesEnabled(seasonKey, policy, config);

    /// <summary>
    /// T10: Evaluates whether a PK Red (Murderer) player drops <paramref name="item"/> on death.
    /// Strictly excludes bound items and <c>[Fun/Clone]</c> items.
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host config.</param>
    /// <param name="isMurderer">Whether the dying player is PK Red (Murderer).</param>
    /// <param name="item">Candidate item.</param>
    /// <param name="rollPercent">Deterministic RNG roll in <c>[0, 99]</c>.</param>
    /// <returns><see langword="true"/> if the item should drop on death.</returns>
    public static bool ShouldPkRedDropItemOnDeath(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        S6S9QuirksConfig? config,
        bool isMurderer,
        Item? item,
        int rollPercent)
    {
        if (!isMurderer || item is null || item.IsBoundToOwner() || FunCloneTag.IsFunClone(item))
        {
            return false;
        }

        if (!IsToggleActive(seasonKey, policy, config, static c => c.PkRedDropItemsOnDeath))
        {
            return false;
        }

        var chance = Math.Clamp(config?.PkRedDropChancePercent ?? 0, 0, 100);
        return chance > 0 && rollPercent >= 0 && rollPercent < chance;
    }
}

/// <summary>
/// Hot-reload domain hook for <see cref="S6S9QuirksConfig"/>, wired into <see cref="ILiveConfigReloadService"/>
/// with atomic <see cref="Volatile"/> snapshot swaps and fail-closed validation.
/// </summary>
public sealed class S6S9QuirksReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<S6S9QuirksConfig>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="S6S9QuirksReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    /// <param name="domain">Target reload domain (defaults to <see cref="LiveReloadDomain.PvpAndSecurity"/>).</param>
    public S6S9QuirksReloadHook(
        Func<string, long, CancellationToken, ValueTask<S6S9QuirksConfig>>? loader = null,
        LiveReloadDomain domain = LiveReloadDomain.PvpAndSecurity)
    {
        this._loader = loader ?? (static (_, _, _) => ValueTask.FromResult(S6S9QuirksConfig.CreateDefault()));
        this.Domain = domain;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain { get; }

    /// <summary>Gets the atomic <see cref="Volatile"/> snapshot store per season.</summary>
    public AtomicSnapshotStore<S6S9QuirksSnapshot> Store { get; } = new();

    /// <summary>Gets the active snapshot for <paramref name="seasonKey"/>, or a default all-OFF snapshot.</summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <returns>The active <see cref="S6S9QuirksSnapshot"/>.</returns>
    public S6S9QuirksSnapshot GetActiveOrDefault(string seasonKey)
        => this.Store.GetSnapshot(seasonKey)
           ?? new S6S9QuirksSnapshot(0L, seasonKey ?? string.Empty, S6S9QuirksConfig.CreateDefault());

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var candidate = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (candidate is null)
        {
            throw new InvalidOperationException("S6S9QuirksConfig candidate cannot be null.");
        }

        var normalized = candidate.Clone();
        if (!S6S9QuirksEvaluator.IsSeasonNine(realmKey))
        {
            normalized.PentagramUnlimitedTrades = false;
        }

        this.Store.Swap(realmKey, new S6S9QuirksSnapshot(revision, realmKey, normalized));
    }
}
