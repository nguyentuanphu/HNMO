// <copyright file="ClassicQuirksEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Classic;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces.LiveReload;
using HNMO.Security.Core;

/// <summary>
/// Immutable hot-reload snapshot of <see cref="ClassicQuirksConfig"/> bound to a monotonic revision.
/// </summary>
/// <param name="Revision">The monotonic hot-reload revision.</param>
/// <param name="IsClassic">Whether the target season is Classic 0.97d.</param>
/// <param name="Config">The validated Classic quirks configuration.</param>
public sealed record ClassicQuirksSnapshot(
    long Revision,
    bool IsClassic,
    ClassicQuirksConfig Config);

/// <summary>
/// Evaluates the 2-layer fail-closed gate (<c>ClassicRules.Active &amp;&amp; Hub ON &amp;&amp; Host ON</c>)
/// for all 6 Classic 0.97d nostalgia and quirks toggles, and provides deterministic gameplay evaluation helpers.
/// </summary>
public static class ClassicQuirksEvaluator
{
    /// <summary>Hub owner master switch key for Classic 0.97d quirks (DEFAULT OFF).</summary>
    public const string HubSwitchKey = "classic_097d_quirks";

    /// <summary>Modern Classic Mana Shield / Soul Barrier damage reduction cap (50%).</summary>
    public const float ModernManaShieldCap = 0.50f;

    /// <summary>Classic legacy Mana Shield / Soul Barrier upper sanity clamp (95%, strictly below 100%).</summary>
    public const float LegacyManaShieldMaxCap = 0.95f;

    /// <summary>Default Classic 0.97d item upgrade ceiling (+11).</summary>
    public const byte DefaultClassicMaxUpgradeLevel = 11;

    /// <summary>Expanded Classic item upgrade ceiling (+15) when <see cref="ClassicQuirksConfig.ClassicAllowPlus15Items"/> is active.</summary>
    public const byte ExpandedClassicMaxUpgradeLevel = 15;

    /// <summary>Minimum safe animation cadence in ticks/frames for agility-breakpoint simulation.</summary>
    public const int MinSafeCadenceTicks = 1;

    /// <summary>Maximum safe animation cadence in ticks/frames for agility-breakpoint simulation.</summary>
    public const int MaxSafeCadenceTicks = 1000;

    /// <summary>0.97p+ skill numbers unlocked when <see cref="ClassicQuirksConfig.ClassicAllowPost097dSkillsAndCombo"/> is active.</summary>
    public static IReadOnlySet<short> Post097dUnlockedSkillNumbers { get; } = new HashSet<short>
    {
        38, // Decay
        39, // Ice Storm
        40, // Nova
        58, // Nova Start
    };

    private static readonly object StateLock = new();
    private static Func<EffectiveFeaturePolicyState>? _policyProviderOverride;
    private static ClassicQuirksConfig? _hostConfigOverride;

    /// <summary>
    /// Gets or sets an optional Hub policy provider override for deterministic unit testing.
    /// When <see langword="null"/>, <see cref="DeveloperHub.EvaluateFeaturePolicy"/> is used.
    /// </summary>
    internal static Func<EffectiveFeaturePolicyState>? PolicyProviderOverride
    {
        get
        {
            lock (StateLock)
            {
                return _policyProviderOverride;
            }
        }
        set
        {
            lock (StateLock)
            {
                _policyProviderOverride = value;
            }
        }
    }

    /// <summary>
    /// Gets or sets the active host <see cref="ClassicQuirksConfig"/> override for the current process/tests.
    /// When <see langword="null"/>, defaults to <see cref="ClassicQuirksConfig.CreateDefault"/> (all OFF).
    /// </summary>
    internal static ClassicQuirksConfig? HostConfigOverride
    {
        get
        {
            lock (StateLock)
            {
                return _hostConfigOverride;
            }
        }
        set
        {
            lock (StateLock)
            {
                _hostConfigOverride = value?.Clone();
            }
        }
    }

    /// <summary>Resets process-wide test overrides back to default fail-closed state.</summary>
    internal static void ResetOverrides()
    {
        lock (StateLock)
        {
            _policyProviderOverride = null;
            _hostConfigOverride = null;
        }
    }

    /// <summary>
    /// Returns whether <paramref name="seasonKey"/> (or the current process when <see langword="null"/>) is Classic 0.97d.
    /// Explicitly returns <see langword="false"/> for <c>s6</c>, <c>s9</c>, and <c>arena</c>.
    /// </summary>
    /// <param name="seasonKey">Optional target season key.</param>
    /// <returns><see langword="true"/> if Classic 0.97d rules apply.</returns>
    public static bool IsClassicSeason(string? seasonKey = null)
    {
        if (!string.IsNullOrWhiteSpace(seasonKey))
        {
            var trimmed = seasonKey.Trim();
            if (string.Equals(trimmed, "classic", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(trimmed, "s6", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "s9", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "arena", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return ClassicRules.Active;
    }

    /// <summary>
    /// Determines whether the hub leaves the Classic 0.97d quirks to the host (see <see cref="HostChoiceFeatures"/>).
    /// </summary>
    /// <param name="policy">The evaluated Hub feature policy state.</param>
    /// <returns><see langword="true"/>, unless the hub closed <see cref="HubSwitchKey"/> or blocked this host.</returns>
    public static bool IsHubSwitchEnabled(EffectiveFeaturePolicyState policy)
        => HostChoiceFeatures.IsOpen(HubSwitchKey, policy);

    /// <summary>
    /// Evaluates whether a specific Classic 0.97d quirk toggle is active using the 2-layer fail-closed gate:
    /// <c>IsClassicSeason &amp;&amp; Hub ON &amp;&amp; Host ON</c>.
    /// </summary>
    /// <param name="seasonKey">Optional season key (<c>null</c> uses current process).</param>
    /// <param name="policy">Evaluated Hub policy.</param>
    /// <param name="config">Host Classic quirks configuration.</param>
    /// <param name="selector">Selector for the specific toggle.</param>
    /// <returns><see langword="true"/> only when all gates are satisfied.</returns>
    public static bool IsToggleActive(
        string? seasonKey,
        EffectiveFeaturePolicyState policy,
        ClassicQuirksConfig? config,
        Func<ClassicQuirksConfig, bool> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        if (!IsClassicSeason(seasonKey) || config is null || !IsHubSwitchEnabled(policy))
        {
            return false;
        }

        return selector(config);
    }

    /// <summary>Evaluates a toggle against the active process policy and host configuration.</summary>
    /// <param name="selector">Selector for the specific toggle.</param>
    /// <param name="seasonKey">Optional season key.</param>
    /// <returns><see langword="true"/> only when Classic, Hub, and Host all enable the toggle.</returns>
    public static bool IsCurrentToggleActive(Func<ClassicQuirksConfig, bool> selector, string? seasonKey = null)
    {
        // Asked at hits and skills: the policy of the hub costs more, so it is only read when the host's switch is on.
        var config = HostConfigOverride ?? LiveReload.QuirksAndFunSettingsStore.Load().ClassicQuirks;
        if (!IsClassicSeason(seasonKey) || config is null || !selector(config))
        {
            return false;
        }

        var policy = (PolicyProviderOverride ?? (() => DeveloperHub.EvaluateFeaturePolicy()))();
        return IsToggleActive(seasonKey, policy, config, selector);
    }

    /// <summary>
    /// Returns whether +12..+15 upgrades and glow are allowed in Classic (stays allowed as in 1.0.9
    /// unless Hub is open and the host explicitly disables <see cref="ClassicQuirksConfig.ClassicAllowPlus15Items"/>).
    /// </summary>
    /// <param name="seasonKey">Optional season key.</param>
    /// <returns><see langword="true"/> if +15 upgrades and glow are allowed.</returns>
    public static bool IsCurrentPlus15Allowed(string? seasonKey = null)
    {
        if (!IsClassicSeason(seasonKey))
        {
            return true;
        }

        var policy = (PolicyProviderOverride ?? (() => DeveloperHub.EvaluateFeaturePolicy()))();
        if (!IsHubSwitchEnabled(policy))
        {
            return true;
        }

        var config = HostConfigOverride ?? LiveReload.QuirksAndFunSettingsStore.Load().ClassicQuirks;
        return config?.ClassicAllowPlus15Items ?? true;
    }

    /// <summary>
    /// Evaluates Soul Barrier / Mana Shield damage reduction percentage.
    /// Default OFF enforces the 50% cap; when <c>ClassicLegacyManaShield</c> is active, removes the 50% cap
    /// and clamps safely to <c>[0, 0.95]</c> (zero NaN/negative/invulnerability).
    /// </summary>
    /// <param name="rawReduction">The raw damage reduction ratio (e.g. 0.72 for 72%).</param>
    /// <param name="isLegacyManaShieldActive">Whether <c>ClassicLegacyManaShield</c> passed the 2-layer gate.</param>
    /// <returns>The safe clamped damage reduction ratio.</returns>
    public static float EvaluateManaShieldReduction(float rawReduction, bool isLegacyManaShieldActive)
    {
        if (!float.IsFinite(rawReduction) || rawReduction <= 0f)
        {
            return 0f;
        }

        var cap = isLegacyManaShieldActive ? LegacyManaShieldMaxCap : ModernManaShieldCap;
        return Math.Clamp(rawReduction, 0f, cap);
    }

    /// <summary>
    /// Applies Mana Shield reduction to incoming damage, guaranteeing non-negative finite damage output.
    /// </summary>
    /// <param name="incomingDamage">Incoming raw damage.</param>
    /// <param name="rawReduction">Raw Mana Shield reduction ratio.</param>
    /// <param name="isLegacyManaShieldActive">Whether <c>ClassicLegacyManaShield</c> passed the 2-layer gate.</param>
    /// <returns>The final damage after Mana Shield reduction (&gt;= 0).</returns>
    public static int ApplyManaShieldDamage(int incomingDamage, float rawReduction, bool isLegacyManaShieldActive)
    {
        if (incomingDamage <= 0)
        {
            return 0;
        }

        var reduction = EvaluateManaShieldReduction(rawReduction, isLegacyManaShieldActive);
        var reduced = incomingDamage - (int)(incomingDamage * reduction);
        return Math.Max(0, reduced);
    }

    /// <summary>
    /// Evaluates Classic 0.97d agility-breakpoint cadence for attack speed, Evil Spirit (9), and Twisting Slash (41).
    /// Never returns &lt;= 0 so tick schedulers cannot loop infinitely or crash.
    /// Wearing a Dinorant or Uniria mount (<paramref name="isMountedOnDinorantOrUniria"/>) bypasses the classic
    /// agility animation stall.
    /// </summary>
    /// <param name="agility">Character agility stat.</param>
    /// <param name="skillNumber">Skill number (e.g. 9 for Evil Spirit, 41 for Twisting Slash, 0 for basic attack).</param>
    /// <param name="standardCadenceTicks">Standard baseline cadence in ticks/ms.</param>
    /// <param name="isAgilityBugActive">Whether <c>ClassicAgilityBugSimulation</c> passed the 2-layer gate.</param>
    /// <param name="isMountedOnDinorantOrUniria">Whether the character is wearing Dinorant or Uniria to bypass animation stall.</param>
    /// <returns>Safe bounded cadence in ticks/ms.</returns>
    public static int EvaluateAgilityBreakpointCadence(
        int agility,
        short skillNumber,
        int standardCadenceTicks,
        bool isAgilityBugActive,
        bool isMountedOnDinorantOrUniria = false)
    {
        var safeStandard = Math.Clamp(standardCadenceTicks, MinSafeCadenceTicks, MaxSafeCadenceTicks);
        if (!isAgilityBugActive || agility < 0)
        {
            return safeStandard;
        }

        // Classic 0.97d breakpoint bands for Evil Spirit (9), Twisting Slash (41), and attack speed.
        var bandDelta = skillNumber switch
        {
            9 => agility switch
            {
                >= 4500 and <= 5499 => -2,
                >= 5500 and <= 6499 => 3, // Classic dead/slow band simulation
                >= 6500 => -3,
                _ => 0,
            },
            41 => agility switch
            {
                >= 3000 and <= 3999 => -1,
                >= 4000 and <= 4799 => 2,
                >= 4800 => -2,
                _ => 0,
            },
            _ => agility switch
            {
                >= 2000 and <= 2999 => -1,
                >= 3000 and <= 3499 => 1,
                >= 3500 => -2,
                _ => 0,
            },
        };

        if (isMountedOnDinorantOrUniria && bandDelta > 0)
        {
            // Classic Dinorant/Uniria mount workaround bypasses the agility animation stall.
            bandDelta = 0;
        }

        return Math.Clamp(safeStandard + bandDelta, MinSafeCadenceTicks, MaxSafeCadenceTicks);
    }

    /// <summary>Gets the Classic item upgrade ceiling (+11 default, +15 when <c>ClassicAllowPlus15Items</c> is active).</summary>
    /// <param name="isAllowPlus15Active">Whether <c>ClassicAllowPlus15Items</c> passed the 2-layer gate.</param>
    /// <returns>The maximum allowed upgrade level.</returns>
    public static byte GetClassicMaxUpgradeLevel(bool isAllowPlus15Active)
        => isAllowPlus15Active ? ExpandedClassicMaxUpgradeLevel : DefaultClassicMaxUpgradeLevel;

    /// <summary>Returns whether a Classic item may be upgraded to <paramref name="targetLevel"/>.</summary>
    /// <param name="targetLevel">Target item level after upgrade.</param>
    /// <param name="isAllowPlus15Active">Whether <c>ClassicAllowPlus15Items</c> passed the 2-layer gate.</param>
    /// <returns><see langword="true"/> if allowed; existing +12..+15 items remain intact when disabled.</returns>
    public static bool CanUpgradeClassicItemToLevel(byte targetLevel, bool isAllowPlus15Active)
        => targetLevel <= GetClassicMaxUpgradeLevel(isAllowPlus15Active);

    /// <summary>Returns whether +15 glow visuals (<c>uxTransmogDropAndClassic15</c>) are enabled on Classic.</summary>
    /// <param name="isAllowPlus15Active">Whether <c>ClassicAllowPlus15Items</c> passed the 2-layer gate.</param>
    /// <returns><see langword="true"/> when +15 visuals are enabled.</returns>
    public static bool IsClassicPlus15GlowEnabled(bool isAllowPlus15Active) => isAllowPlus15Active;

    /// <summary>Returns whether MuHelper / AutoPlay is permitted on Classic 0.97d.</summary>
    /// <param name="isAllowMuHelperActive">Whether <c>ClassicAllowMuHelperAutoPlay</c> passed the 2-layer gate.</param>
    /// <returns><see langword="true"/> only when Classic AutoPlay override is active.</returns>
    public static bool IsClassicMuHelperAllowed(bool isAllowMuHelperActive) => isAllowMuHelperActive;

    /// <summary>
    /// Returns whether skill <paramref name="skillNumber"/> is allowed on Classic 0.97d,
    /// unlocking 0.97p+ skills (Decay, Ice Storm, Nova) only when <paramref name="isPost097dSkillsActive"/> is true.
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <param name="isPost097dSkillsActive">Whether <c>ClassicAllowPost097dSkillsAndCombo</c> passed the 2-layer gate.</param>
    /// <returns><see langword="true"/> if the skill is allowed.</returns>
    public static bool IsClassicSkillAllowed(short skillNumber, bool isPost097dSkillsActive)
        => ClassicRules.AllowedSkillNumbers.Contains(skillNumber)
           || (isPost097dSkillsActive && Post097dUnlockedSkillNumbers.Contains(skillNumber));

    /// <summary>
    /// Evaluates Chaos Machine bonus percentage from modern Luck Charm and Chaos Assembly Protection Charm.
    /// When <c>ClassicStrictChaosMachineRates</c> is active, modern charm bonuses are disabled (0%).
    /// </summary>
    /// <param name="luckCharmBonusPercent">Configured Luck Charm bonus.</param>
    /// <param name="protectionCharmActive">Whether Chaos Assembly Protection Charm was placed.</param>
    /// <param name="isStrictChaosActive">Whether <c>ClassicStrictChaosMachineRates</c> passed the 2-layer gate.</param>
    /// <returns>The effective charm bonus percentage and whether protection charm applies.</returns>
    public static (int EffectiveLuckBonusPercent, bool EffectiveProtectionCharmActive) EvaluateChaosCharmBonuses(
        int luckCharmBonusPercent,
        bool protectionCharmActive,
        bool isStrictChaosActive)
    {
        if (isStrictChaosActive)
        {
            return (0, false);
        }

        return (Math.Max(0, luckCharmBonusPercent), protectionCharmActive);
    }
}

/// <summary>
/// Hot-reload domain hook for <see cref="ClassicQuirksConfig"/>, wired into <see cref="ILiveConfigReloadService"/>
/// with atomic <see cref="Volatile"/> snapshot swaps and fail-closed validation.
/// </summary>
public sealed class ClassicQuirksReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<ClassicQuirksConfig>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClassicQuirksReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    /// <param name="domain">Target reload domain (defaults to <see cref="LiveReloadDomain.PvpAndSecurity"/>).</param>
    public ClassicQuirksReloadHook(
        Func<string, long, CancellationToken, ValueTask<ClassicQuirksConfig>>? loader = null,
        LiveReloadDomain domain = LiveReloadDomain.PvpAndSecurity)
    {
        this._loader = loader ?? (static (_, _, _) => ValueTask.FromResult(ClassicQuirksConfig.CreateDefault()));
        this.Domain = domain;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain { get; }

    /// <summary>Gets the atomic <see cref="Volatile"/> snapshot store for Classic quirks.</summary>
    public AtomicSnapshotStore<ClassicQuirksSnapshot> Store { get; } = new();

    /// <summary>Gets the active snapshot for <paramref name="seasonKey"/>, or a default all-OFF snapshot.</summary>
    /// <param name="seasonKey">The target season key.</param>
    /// <returns>The active <see cref="ClassicQuirksSnapshot"/>.</returns>
    public ClassicQuirksSnapshot GetActiveOrDefault(string seasonKey)
        => this.Store.GetSnapshot(seasonKey)
           ?? new ClassicQuirksSnapshot(0L, ClassicQuirksEvaluator.IsClassicSeason(seasonKey), ClassicQuirksConfig.CreateDefault());

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var candidate = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (candidate is null)
        {
            throw new InvalidOperationException("ClassicQuirksConfig candidate cannot be null.");
        }

        var isClassic = ClassicQuirksEvaluator.IsClassicSeason(realmKey);
        var normalized = candidate.Clone();
        this.Store.Swap(realmKey, new ClassicQuirksSnapshot(revision, isClassic, normalized));
        if (isClassic)
        {
            ClassicQuirksEvaluator.HostConfigOverride = normalized;
        }
    }
}
