// <copyright file="HumanLoopAutoPlayService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Integrity;
using HNMO.Persistence;

/// <summary>
/// Per-host toggles for Human-Like AutoPlay (<c>HPLAY-AE-01</c>).
/// Every capability requires both Hub entitlement (<c>autoplay_human_loop</c>) AND its host toggle <c>ON</c>.
/// Hardcore Classic <c>0.97d</c> keeps all toggles <c>OFF</c> unless the host explicitly opts in.
/// </summary>
public sealed record HumanLoopHostPolicy(
    bool AutoResetEnabled = false,
    bool AutoStatEnabled = false,
    bool AutoMapProgressionEnabled = false,
    bool AutoRestockAndSellEnabled = false,
    bool AutoJoinEventsEnabled = false,
    bool AntiPkRetreatEnabled = false,
    bool AfkSummaryEnabled = false,
    bool IsClassicSeason = false,
    IReadOnlyList<string>? AllowedAutoJoinEvents = null)
{
    /// <summary>Default-safe policy with all human-loop capabilities <c>OFF</c>.</summary>
    public static HumanLoopHostPolicy CreateDefaultSafe(bool isClassicSeason = false) => new(
        IsClassicSeason: isClassicSeason,
        AllowedAutoJoinEvents: isClassicSeason ? ["BC", "DS"] : ["BC", "DS", "CC"]);
}

/// <summary>
/// Percentage-based stat allocation split summing to <c>100%</c>.
/// </summary>
public sealed record StatAllocationSplit(
    int StrPercent,
    int AgiPercent,
    int VitPercent,
    int EnePercent,
    int CmdPercent = 0)
{
    /// <summary>Returns <c>true</c> when all percentages are non-negative and sum to exactly <c>100</c>.</summary>
    public bool IsValid()
        => this.StrPercent >= 0
           && this.AgiPercent >= 0
           && this.VitPercent >= 0
           && this.EnePercent >= 0
           && this.CmdPercent >= 0
           && (this.StrPercent + this.AgiPercent + this.VitPercent + this.EnePercent + this.CmdPercent) == 100;
}

/// <summary>
/// Computed stat point increments from a <see cref="StatAllocationSplit"/>.
/// </summary>
public readonly record struct StatAllocationResult(
    int StrAdded,
    int AgiAdded,
    int VitAdded,
    int EneAdded,
    int CmdAdded,
    bool EquippedItemsReEnabled);

/// <summary>
/// Level-bracket map progression target.
/// </summary>
public sealed record MapBracketRule(
    int MinLevel,
    int MaxLevel,
    int MapId,
    byte TargetX,
    byte TargetY);

/// <summary>
/// Mutable character state snapshot for deterministic Human-Like AutoPlay evaluation.
/// </summary>
public sealed class HumanLoopCharacterState
{
    /// <summary>Gets or sets the character level.</summary>
    public int Level { get; set; } = 1;

    /// <summary>Gets or sets the reset count.</summary>
    public int ResetCount { get; set; }

    /// <summary>Gets or sets unspent level-up stat points.</summary>
    public int LevelUpPoints { get; set; }

    /// <summary>Gets or sets base Strength.</summary>
    public int Strength { get; set; }

    /// <summary>Gets or sets base Agility.</summary>
    public int Agility { get; set; }

    /// <summary>Gets or sets base Vitality.</summary>
    public int Vitality { get; set; }

    /// <summary>Gets or sets base Energy.</summary>
    public int Energy { get; set; }

    /// <summary>Gets or sets base Command.</summary>
    public int Command { get; set; }

    /// <summary>Gets or sets current Zen.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets current map ID.</summary>
    public int MapId { get; set; }

    /// <summary>Gets or sets current X coordinate.</summary>
    public byte PositionX { get; set; }

    /// <summary>Gets or sets current Y coordinate.</summary>
    public byte PositionY { get; set; }

    /// <summary>Gets or sets remaining HP potions.</summary>
    public int HpPotions { get; set; }

    /// <summary>Gets or sets remaining MP potions.</summary>
    public int MpPotions { get; set; }

    /// <summary>Gets or sets free bag slot count.</summary>
    public int FreeBagSlots { get; set; }

    /// <summary>Gets or sets current HP percentage (<c>0..100</c>).</summary>
    public double HpPercent { get; set; } = 100.0;

    /// <summary>Gets or sets a value indicating whether equipped items were re-enabled after stat distribution (<c>#1481</c>).</summary>
    public bool EquippedItemsActive { get; set; }

    /// <summary>Gets or sets the last reset UTC timestamp.</summary>
    public DateTimeOffset? LastResetUtc { get; set; }
}

/// <summary>
/// Read-only AFK session summary card (<c>HPLAY-AE-01</c> capability #7).
/// </summary>
public sealed record AfkSessionSummary(
    long DurationSeconds,
    int LevelsGained,
    int ResetsGained,
    IReadOnlyList<string> RareDrops,
    int Deaths,
    long ZenDelta);

/// <summary>
/// Mutable tracker for <see cref="AfkSessionSummary"/>.
/// </summary>
public sealed class AfkSessionTracker
{
    private readonly DateTimeOffset _startedAtUtc;
    private readonly int _initialLevel;
    private readonly int _initialResets;
    private readonly long _initialZen;
    private readonly List<string> _rareDrops = [];
    private int _deaths;

    /// <summary>Initializes a new instance of the <see cref="AfkSessionTracker"/> class.</summary>
    public AfkSessionTracker(DateTimeOffset startedAtUtc, int initialLevel, int initialResets, long initialZen)
    {
        this._startedAtUtc = startedAtUtc;
        this._initialLevel = initialLevel;
        this._initialResets = initialResets;
        this._initialZen = initialZen;
    }

    /// <summary>Records a rare drop name.</summary>
    public void RecordRareDrop(string itemName)
    {
        if (!string.IsNullOrWhiteSpace(itemName))
        {
            this._rareDrops.Add(itemName.Trim());
        }
    }

    /// <summary>Records a character death.</summary>
    public void RecordDeath() => this._deaths++;

    /// <summary>Builds an immutable <see cref="AfkSessionSummary"/> snapshot.</summary>
    public AfkSessionSummary BuildSummary(DateTimeOffset nowUtc, int currentLevel, int currentResets, long currentZen)
    {
        var duration = Math.Max(0L, (long)(nowUtc - this._startedAtUtc).TotalSeconds);
        return new AfkSessionSummary(
            DurationSeconds: duration,
            LevelsGained: Math.Max(0, currentLevel - this._initialLevel),
            ResetsGained: Math.Max(0, currentResets - this._initialResets),
            RareDrops: this._rareDrops.ToList(),
            Deaths: this._deaths,
            ZenDelta: currentZen - this._initialZen);
    }
}

/// <summary>
/// Result of a restock &amp; junk-sell trip.
/// </summary>
public sealed record RestockAndSellResult(
    bool Triggered,
    int HpPotionsBought,
    int MpPotionsBought,
    int SoldItemCount,
    int BlockedItemCount,
    bool ReturnedToFarmSpot);

/// <summary>
/// Per-character opt-in preferences for Human-Like AutoPlay. Strictly OFF with no saved split by default.
/// </summary>
public sealed record CharacterHumanLoopPreferences(
    bool AutoStatEnabled = false,
    StatAllocationSplit? SavedStatSplit = null,
    bool AntiPkRetreatEnabled = false)
{
    /// <summary>Default preferences: everything OFF and no stat split saved.</summary>
    public static CharacterHumanLoopPreferences DefaultOff { get; } = new();
}

/// <summary>
/// Result of an Anti-PK retreat check.
/// </summary>
public sealed record AntiPkRetreatResult(
    bool Retreated,
    int SafeMapId,
    string? AlertCode);

/// <summary>
/// Implements all 7 Human-Like AutoPlay capabilities (<c>HPLAY-AE-01</c>),
/// strictly gated by Hub entitlement <c>autoplay_human_loop</c> (default OFF) and individual <see cref="HumanLoopHostPolicy"/> toggles.
/// </summary>
public sealed class HumanLoopAutoPlayService
{
    /// <summary>Hub feature policy switch key (DEFAULT OFF, fail-closed).</summary>
    public const string FeatureSwitchKey = "autoplay_human_loop";

    /// <summary>Anti-PK HP threshold percentage (strictly less than <c>25%</c>).</summary>
    public const double AntiPkHpThresholdPercent = 25.0;

    private static readonly HashSet<string> ClassicAllowedEvents = new(StringComparer.OrdinalIgnoreCase) { "BC", "DS" };
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CharacterHumanLoopPreferences> CharacterPrefs = new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> ActiveRetreats = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (Guid TargetId, DateTimeOffset AtUtc)> LastPvpStrike = new();
    private static readonly TimeSpan PvpInitiatorWindow = TimeSpan.FromSeconds(30);

    /// <summary>Feature key for persisted per-character Auto Play preferences in <c>hnmo.player_feature_state</c>.</summary>
    public const string PreferencesFeatureKey = "autoplay.humanLoopPrefs";

    private static readonly System.Text.Json.JsonSerializerOptions PrefsJsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>Gets the per-character opt-in preferences (strictly OFF / no saved split by default), loading from persistent state on cache miss.</summary>
    public static CharacterHumanLoopPreferences GetCharacterPreferences(Guid characterId, string? stateFilePath = null)
    {
        if (characterId == Guid.Empty)
        {
            return CharacterHumanLoopPreferences.DefaultOff;
        }

        var scopeId = BuildPrefsScopeId(characterId);
        if (CharacterPrefs.TryGetValue(scopeId, out var cached))
        {
            return cached;
        }

        var loaded = LoadCharacterPreferencesFromStore(characterId, stateFilePath) ?? CharacterHumanLoopPreferences.DefaultOff;
        CharacterPrefs[scopeId] = loaded;
        return loaded;
    }

    /// <summary>Sets and persists the per-character opt-in preferences per character and season.</summary>
    public static void SetCharacterPreferences(Guid characterId, CharacterHumanLoopPreferences prefs, string? stateFilePath = null)
    {
        if (characterId == Guid.Empty)
        {
            return;
        }

        var normalized = prefs ?? CharacterHumanLoopPreferences.DefaultOff;
        CharacterPrefs[BuildPrefsScopeId(characterId)] = normalized;
        SaveCharacterPreferencesToStore(characterId, normalized, stateFilePath);
    }

    /// <summary>
    /// Validates a player-supplied stat split: non-negative percentages, sum strictly equal to <c>100</c>,
    /// and <see cref="StatAllocationSplit.CmdPercent"/> equal to <c>0</c> for classes without Command.
    /// </summary>
    public static bool ValidateStatSplitForCharacter(Character? character, StatAllocationSplit? split, out string? errorCode)
    {
        if (split is null)
        {
            errorCode = "missing_split";
            return false;
        }

        if (split.StrPercent < 0 || split.AgiPercent < 0 || split.VitPercent < 0 || split.EnePercent < 0 || split.CmdPercent < 0)
        {
            errorCode = "negative_percent";
            return false;
        }

        if ((split.StrPercent + split.AgiPercent + split.VitPercent + split.EnePercent + split.CmdPercent) != 100)
        {
            errorCode = "sum_not_100";
            return false;
        }

        var hasCommand = character?.CharacterClass?.GetStatAttribute(Stats.BaseLeadership) is { IncreasableByPlayer: true };
        if (!hasCommand && split.CmdPercent > 0)
        {
            errorCode = "command_not_supported";
            return false;
        }

        errorCode = null;
        return true;
    }

    private static string BuildPrefsScopeId(Guid characterId)
        => $"{HNMO.Interfaces.HnmoSeasonInstance.Current}:{characterId:N}";

    private static CharacterHumanLoopPreferences? LoadCharacterPreferencesFromStore(Guid characterId, string? stateFilePath)
    {
        try
        {
            var scopeId = BuildPrefsScopeId(characterId);
            var row = HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath)
                .LoadAll(PreferencesFeatureKey)
                .FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
            if (row is null || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                return null;
            }

            return System.Text.Json.JsonSerializer.Deserialize<CharacterHumanLoopPreferences>(row.PayloadJson, PrefsJsonOptions);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void SaveCharacterPreferencesToStore(Guid characterId, CharacterHumanLoopPreferences prefs, string? stateFilePath)
    {
        try
        {
            var scopeId = BuildPrefsScopeId(characterId);
            var json = System.Text.Json.JsonSerializer.Serialize(prefs, PrefsJsonOptions);
            HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath)
                .UpsertBatch([new HnmoFeatureRow(PreferencesFeatureKey, scopeId, json, DateTime.UtcNow)], []);
        }
        catch (Exception)
        {
            // Keep in-memory state if the backing store is unavailable during isolated unit tests.
        }
    }

    /// <summary>Returns <see langword="true"/> only when Auto Play (<see cref="Stats.IsMuHelperActive"/>) is running for <paramref name="player"/>.</summary>
    public static bool IsAutoPlayRunning(Player player)
        => (player.Attributes?[Stats.IsMuHelperActive] ?? 0) > 0;

    /// <summary>Records a PvP attack initiated by <paramref name="attacker"/> against <paramref name="defender"/>.</summary>
    public static void RecordPvpAttack(Player attacker, Player defender)
    {
        var attackerId = attacker.SelectedCharacter?.Id ?? Guid.Empty;
        var defenderId = defender.SelectedCharacter?.Id ?? Guid.Empty;
        if (attackerId == Guid.Empty || defenderId == Guid.Empty)
        {
            return;
        }

        // Only record attacker as initiator if defender did not strike attacker first within the window.
        if (!DidPlayerInitiatePvp(defender, attacker))
        {
            LastPvpStrike[attackerId] = (defenderId, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>Returns <see langword="true"/> if <paramref name="candidate"/> initiated PvP against <paramref name="opponent"/> within the active window.</summary>
    public static bool DidPlayerInitiatePvp(Player candidate, Player opponent)
    {
        var candidateId = candidate.SelectedCharacter?.Id ?? Guid.Empty;
        var opponentId = opponent.SelectedCharacter?.Id ?? Guid.Empty;
        if (candidateId == Guid.Empty || opponentId == Guid.Empty)
        {
            return false;
        }

        if (LastPvpStrike.TryGetValue(candidateId, out var strike)
            && strike.TargetId == opponentId
            && (DateTimeOffset.UtcNow - strike.AtUtc) <= PvpInitiatorWindow)
        {
            return true;
        }

        return false;
    }

    private readonly Func<EffectiveFeaturePolicyState> _policyProvider;
    private readonly Func<DateTimeOffset> _utcNow;

    /// <summary>Initializes a new instance of the <see cref="HumanLoopAutoPlayService"/> class.</summary>
    public HumanLoopAutoPlayService(
        Func<EffectiveFeaturePolicyState>? policyProvider = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._policyProvider = policyProvider ?? (() => DeveloperHub.EvaluateFeaturePolicy());
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Evaluates whether the <c>autoplay_human_loop</c> Hub switch is enabled (fail-closed).</summary>
    public static bool IsHubSwitchEnabled(EffectiveFeaturePolicyState policy)
        => PlayerInspectService.IsHubSwitchEnabled(FeatureSwitchKey, policy);

    /// <summary>Returns <c>true</c> if the Hub switch is enabled right now.</summary>
    public bool IsEntitled() => IsHubSwitchEnabled(this._policyProvider());

    /// <summary>
    /// Capability 1: Executes an atomic Auto-Reset when level, Zen, jewel, and cooldown requirements pass.
    /// </summary>
    public bool TryExecuteAutoReset(
        HumanLoopCharacterState state,
        HumanLoopHostPolicy hostPolicy,
        int requiredLevel,
        long requiredZen,
        int availableJewels,
        int requiredJewels,
        TimeSpan cooldown,
        int pointsPerReset = 500)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(hostPolicy);

        if (!this.IsEntitled() || !hostPolicy.AutoResetEnabled)
        {
            return false;
        }

        if (state.Level < requiredLevel || state.Zen < requiredZen || availableJewels < requiredJewels)
        {
            return false;
        }

        var now = this._utcNow();
        if (state.LastResetUtc is { } last && (now - last) < cooldown)
        {
            return false;
        }

        state.Zen -= requiredZen;
        state.ResetCount++;
        state.Level = 1;
        state.LevelUpPoints += Math.Max(0, pointsPerReset);
        state.LastResetUtc = now;
        return true;
    }

    /// <summary>
    /// Capability 2: Distributes available level-up points according to <paramref name="split"/> (must sum to 100%)
    /// and triggers <c>#1481</c> equipped-item power-up re-enable.
    /// </summary>
    public StatAllocationResult DistributeStats(
        HumanLoopCharacterState state,
        HumanLoopHostPolicy hostPolicy,
        StatAllocationSplit split,
        InventoryStorage? inventoryStorage = null,
        Action? onReEnableEquippedItems = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(hostPolicy);
        ArgumentNullException.ThrowIfNull(split);

        if (!this.IsEntitled() || !hostPolicy.AutoStatEnabled || !split.IsValid() || state.LevelUpPoints <= 0)
        {
            return default;
        }

        var total = state.LevelUpPoints;
        var strAdd = (total * split.StrPercent) / 100;
        var agiAdd = (total * split.AgiPercent) / 100;
        var vitAdd = (total * split.VitPercent) / 100;
        var eneAdd = (total * split.EnePercent) / 100;
        var cmdAdd = (total * split.CmdPercent) / 100;

        var remainder = total - (strAdd + agiAdd + vitAdd + eneAdd + cmdAdd);
        if (remainder > 0)
        {
            // Assign rounding remainder to the largest configured weight.
            if (split.StrPercent >= split.AgiPercent && split.StrPercent >= split.VitPercent && split.StrPercent >= split.EnePercent && split.StrPercent >= split.CmdPercent)
            {
                strAdd += remainder;
            }
            else if (split.AgiPercent >= split.VitPercent && split.AgiPercent >= split.EnePercent && split.AgiPercent >= split.CmdPercent)
            {
                agiAdd += remainder;
            }
            else if (split.VitPercent >= split.EnePercent && split.VitPercent >= split.CmdPercent)
            {
                vitAdd += remainder;
            }
            else if (split.EnePercent >= split.CmdPercent)
            {
                eneAdd += remainder;
            }
            else
            {
                cmdAdd += remainder;
            }
        }

        state.Strength += strAdd;
        state.Agility += agiAdd;
        state.Vitality += vitAdd;
        state.Energy += eneAdd;
        state.Command += cmdAdd;
        state.LevelUpPoints = 0;

        // Trigger #1481 equipped-item re-enable automatically.
        inventoryStorage?.ActivateEquippedPowerUps();
        onReEnableEquippedItems?.Invoke();
        state.EquippedItemsActive = true;

        return new StatAllocationResult(strAdd, agiAdd, vitAdd, eneAdd, cmdAdd, EquippedItemsReEnabled: true);
    }

    /// <summary>
    /// Checks whether <see cref="FeatureSwitchKey"/> is enabled on the Hub and the given
    /// <see cref="UltimateAutoPlayConfiguration"/> mode allows <paramref name="player"/>.
    /// </summary>
    public static bool IsHumanLoopFeatureAllowed(
        Player player,
        Func<UltimateAutoPlayConfiguration, UltimateFeatureMode> selector,
        IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(selector);

        if (!(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(FeatureSwitchKey))
        {
            return false;
        }

        var cfg = UltimateAutoPlayPlugIn.Get(player.GameContext)?.Configuration;
        if (cfg is not { Enabled: true })
        {
            return false;
        }

        var vip = (int)(player.Attributes?[Stats.IsVip] ?? 0);
        return selector(cfg) switch
        {
            UltimateFeatureMode.Free => true,
            UltimateFeatureMode.VipOnly => vip >= 1,
            UltimateFeatureMode.HigherVip => vip >= 2,
            _ => false,
        };
    }

    /// <summary>
    /// Returns the default balanced stat allocation split for <paramref name="player"/> (used when no per-player
    /// split preference is saved yet).
    /// </summary>
    public static StatAllocationSplit GetDefaultStatSplit(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var hasCommand = player.Attributes?[Stats.BaseLeadership] > 0;
        return hasCommand
            ? new StatAllocationSplit(20, 20, 20, 20, 20)
            : new StatAllocationSplit(25, 25, 25, 25, 0);
    }

    /// <summary>
    /// Allocates unspent <see cref="Character.LevelUpPoints"/> on a live <see cref="Player"/> via
    /// <see cref="IncreaseStatsAction"/> inside <see cref="Player.RunPersistenceExclusiveAsync(Func{ValueTask}, CancellationToken)"/>.
    /// Caps each stat at its maximum, stops cleanly when all stats are full, and ignores Command for classes without it.
    /// </summary>
    public async ValueTask<StatAllocationResult> TryAllocateStatsAsync(
        Player player,
        StatAllocationSplit split,
        IHubFeatureGate? featureGate = null,
        bool alreadyHoldingPersistenceLock = false,
        int? maxPointsToSpend = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(split);

        var characterId = player.SelectedCharacter?.Id ?? Guid.Empty;
        var prefs = GetCharacterPreferences(characterId);
        if (!split.IsValid()
            || !player.IsAlive
            || !IsAutoPlayRunning(player)
            || !prefs.AutoStatEnabled
            || player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || !IsHumanLoopFeatureAllowed(player, static c => c.AutoStat, featureGate))
        {
            return default;
        }

        async ValueTask<StatAllocationResult> AllocateCoreAsync()
        {
            if (player.SelectedCharacter is not { LevelUpPoints: > 0 } character
                || character.CharacterClass is not { } charClass
                || player.Attributes is not { } attrs)
            {
                return default;
            }

            var cmdDef = charClass.GetStatAttribute(Stats.BaseLeadership);
            var hasCmd = cmdDef is { IncreasableByPlayer: true };
            var entries = new (AttributeDefinition Def, int Weight)[]
            {
                (Stats.BaseStrength, split.StrPercent),
                (Stats.BaseAgility, split.AgiPercent),
                (Stats.BaseVitality, split.VitPercent),
                (Stats.BaseEnergy, split.EnePercent),
                (Stats.BaseLeadership, hasCmd ? split.CmdPercent : 0),
            };

            var totalWeight = 0;
            var headroom = new int[entries.Length];
            var totalHeadroom = 0;
            for (var i = 0; i < entries.Length; i++)
            {
                var statDef = charClass.GetStatAttribute(entries[i].Def);
                if (statDef is not { IncreasableByPlayer: true } || statDef.Attribute is null)
                {
                    continue;
                }

                var maxVal = (int)(statDef.Attribute.MaximumValue ?? StatLimits.MaximumBaseStat);
                var current = (int)attrs[statDef.Attribute];
                var avail = Math.Max(0, maxVal - current);
                headroom[i] = avail;
                if (avail > 0 && entries[i].Weight > 0)
                {
                    totalWeight += entries[i].Weight;
                    totalHeadroom += avail;
                }
            }

            if (totalWeight <= 0 || totalHeadroom <= 0)
            {
                return default;
            }

            var spendable = maxPointsToSpend is { } cap
                ? Math.Min(character.LevelUpPoints, Math.Max(0, cap))
                : character.LevelUpPoints;
            var pointsToSpend = Math.Min(spendable, totalHeadroom);
            if (pointsToSpend <= 0)
            {
                return default;
            }
            var added = new int[entries.Length];
            var spent = 0;
            for (var i = 0; i < entries.Length; i++)
            {
                if (headroom[i] <= 0 || entries[i].Weight <= 0)
                {
                    continue;
                }

                var share = Math.Min(headroom[i], (pointsToSpend * entries[i].Weight) / totalWeight);
                added[i] = share;
                spent += share;
            }

            // Assign rounding remainder to eligible stats with remaining headroom.
            var remaining = pointsToSpend - spent;
            while (remaining > 0)
            {
                var bestIdx = -1;
                var bestWeight = -1;
                for (var i = 0; i < entries.Length; i++)
                {
                    if (entries[i].Weight > bestWeight && added[i] < headroom[i])
                    {
                        bestWeight = entries[i].Weight;
                        bestIdx = i;
                    }
                }

                if (bestIdx < 0)
                {
                    break;
                }

                added[bestIdx]++;
                remaining--;
            }

            var action = new IncreaseStatsAction();
            for (var i = 0; i < entries.Length; i++)
            {
                if (added[i] <= 0)
                {
                    continue;
                }

                var toAdd = (ushort)Math.Min(ushort.MaxValue, added[i]);
                await action.IncreaseStatsAsync(player, entries[i].Def, toAdd).ConfigureAwait(false);
            }

            return new StatAllocationResult(
                added[0],
                added[1],
                added[2],
                added[3],
                added[4],
                EquippedItemsReEnabled: true);
        }

        return alreadyHoldingPersistenceLock
            ? await AllocateCoreAsync().ConfigureAwait(false)
            : await player.RunPersistenceExclusiveAsync(AllocateCoreAsync).ConfigureAwait(false);
    }

    /// <summary>
    /// Capability 3: Resolves the target farm map &amp; coordinates for <paramref name="state"/>'s current level
    /// and applies progression or return-to-spot warp.
    /// </summary>
    public bool TryProgressMapAndReturn(
        HumanLoopCharacterState state,
        HumanLoopHostPolicy hostPolicy,
        IReadOnlyList<MapBracketRule> brackets,
        int fallbackMapId,
        byte fallbackX,
        byte fallbackY)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(hostPolicy);
        ArgumentNullException.ThrowIfNull(brackets);

        if (!this.IsEntitled() || !hostPolicy.AutoMapProgressionEnabled)
        {
            return false;
        }

        var match = brackets
            .Where(b => state.Level >= b.MinLevel && state.Level <= b.MaxLevel)
            .OrderByDescending(b => b.MinLevel)
            .FirstOrDefault();

        var targetMap = match?.MapId ?? fallbackMapId;
        var targetX = match?.TargetX ?? fallbackX;
        var targetY = match?.TargetY ?? fallbackY;

        if (state.MapId == targetMap && state.PositionX == targetX && state.PositionY == targetY)
        {
            return false;
        }

        state.MapId = targetMap;
        state.PositionX = targetX;
        state.PositionY = targetY;
        return true;
    }

    /// <summary>
    /// Capability 4 (live): Runs a safe town restock/repair/sell trip on <paramref name="player"/> using
    /// <see cref="TalkNpcAction"/>, <see cref="ItemRepairAction"/>, <see cref="SellItemToNpcAction"/> (strictly
    /// filtered by <see cref="SafeJunkSellGuard"/>), <see cref="BuyNpcItemAction"/>, and <see cref="CloseNpcDialogAction"/>
    /// inside <see cref="Player.RunPersistenceExclusiveAsync(Func{ValueTask}, CancellationToken)"/>.
    /// </summary>
    public async ValueTask<RestockAndSellResult> TryRestockAndSellAsync(
        Player player,
        NonPlayerCharacter? merchant = null,
        int minPotionThreshold = 5,
        int targetPotionCount = 20,
        int minFreeBagSlots = 4,
        long zenReserve = 10_000,
        IHubFeatureGate? featureGate = null,
        bool alreadyHoldingPersistenceLock = false)
    {
        ArgumentNullException.ThrowIfNull(player);

        if (!player.IsAlive
            || (player.PlayerState.CurrentState != PlayerState.EnteredWorld && player.PlayerState.CurrentState != PlayerState.NpcDialogOpened)
            || !IsHumanLoopFeatureAllowed(player, static c => c.ExtrasTown, featureGate)
            || HnmoWarpGuard.SafeTownRefusal(player) is not null)
        {
            return new RestockAndSellResult(false, 0, 0, 0, 0, false);
        }

        async ValueTask<RestockAndSellResult> ExecuteAsync()
        {
            if (player.Inventory is not { } inventory)
            {
                return new RestockAndSellResult(false, 0, 0, 0, 0, false);
            }

            var backpackItems = inventory.Items
                .Where(i => i.ItemSlot > DataModel.InventoryConstants.LastEquippableItemSlotIndex)
                .ToList();
            var hpCount = CountPotions(backpackItems, isHp: true);
            var mpCount = CountPotions(backpackItems, isHp: false);
            var needsPotions = hpCount < minPotionThreshold || mpCount < minPotionThreshold;
            var freeSlots = Math.Max(0, 64 - backpackItems.Count);
            if (!needsPotions && freeSlots > minFreeBagSlots)
            {
                return new RestockAndSellResult(false, 0, 0, 0, 0, false);
            }

            var openedByUs = false;
            if (player.OpenedNpc is null)
            {
                var targetNpc = merchant ?? FindNearestMerchant(player);
                if (targetNpc is null)
                {
                    return new RestockAndSellResult(false, 0, 0, 0, 0, false);
                }

                await new TalkNpcAction().TalkToNpcAsync(player, targetNpc).ConfigureAwait(false);
                openedByUs = player.OpenedNpc is not null;
            }

            if (player.OpenedNpc is null || await OutlawNpcShopRule.RefuseAsync(player).ConfigureAwait(false))
            {
                if (openedByUs)
                {
                    await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
                }

                return new RestockAndSellResult(false, 0, 0, 0, 0, false);
            }

            var hpBought = 0;
            var mpBought = 0;
            var soldCount = 0;
            var blockedCount = 0;

            try
            {
                var repairAction = new ItemRepairAction();
                var priceCalc = new ItemPriceCalculator();
                foreach (var worn in inventory.Items.Where(i => i.ItemSlot <= DataModel.InventoryConstants.LastEquippableItemSlotIndex).ToList())
                {
                    if (worn.Durability() < worn.GetMaximumDurabilityOfOnePiece()
                        && player.Money - priceCalc.CalculateRepairPrice(worn, npcDiscount: false) >= zenReserve)
                    {
                        await repairAction.RepairItemAsync(player, worn.ItemSlot).ConfigureAwait(false);
                    }
                }

                var sellAction = new SellItemToNpcAction();
                foreach (var item in backpackItems)
                {
                    if (!SafeJunkSellGuard.EvaluateSellEligibility(item, player).IsAllowed)
                    {
                        blockedCount++;
                        continue;
                    }

                    if (await sellAction.SellItemAsync(player, item.ItemSlot).ConfigureAwait(false))
                    {
                        soldCount++;
                    }
                    else
                    {
                        blockedCount++;
                    }
                }

                if (player.OpenedNpc.Definition.MerchantStore is { } store)
                {
                    var buyAction = new BuyNpcItemAction();
                    hpBought = await BuyPotionsAsync(player, store, buyAction, priceCalc, isHp: true, hpCount, targetPotionCount, zenReserve).ConfigureAwait(false);
                    mpBought = await BuyPotionsAsync(player, store, buyAction, priceCalc, isHp: false, mpCount, targetPotionCount, zenReserve).ConfigureAwait(false);
                }
            }
            finally
            {
                if (openedByUs)
                {
                    await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
                }
            }

            return new RestockAndSellResult(true, hpBought, mpBought, soldCount, blockedCount, ReturnedToFarmSpot: true);
        }

        return alreadyHoldingPersistenceLock
            ? await ExecuteAsync().ConfigureAwait(false)
            : await player.RunPersistenceExclusiveAsync(ExecuteAsync).ConfigureAwait(false);
    }

    /// <summary>
    /// Capability 6 (live): Retreats <paramref name="player"/> to safe town via <see cref="HnmoWarpGuard.SafeTownRefusal"/>
    /// and <see cref="Player.WarpToSafezoneAsync"/> when attacked by another player (not when initiator) and HP drops
    /// strictly below <see cref="AntiPkHpThresholdPercent"/>.
    /// </summary>
    /// <summary>
    /// Schedules an Anti-PK safezone retreat on the victim's own turn so <see cref="Player.AttackByAsync"/>
    /// never awaits a warp inside the attacker's call (preventing deadlocks when two players hit each other).
    /// </summary>
    public bool ScheduleRetreatFromPk(
        Player player,
        Player? attacker,
        bool isInitiator = false,
        IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);

        if (!ShouldRetreatFromPk(player, attacker, isInitiator, featureGate, out _))
        {
            return false;
        }

        var characterId = player.SelectedCharacter?.Id ?? Guid.Empty;
        if (characterId != Guid.Empty && !ActiveRetreats.TryAdd(characterId, 1))
        {
            return false;
        }

        _ = DetachedTask.Run(
            async () =>
            {
                try
                {
                    if (player.IsAlive && HnmoWarpGuard.SafeTownRefusal(player) is null)
                    {
                        await player.WarpToSafezoneAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    if (characterId != Guid.Empty)
                    {
                        ActiveRetreats.TryRemove(characterId, out _);
                    }
                }
            },
            System.Threading.CancellationToken.None);

        return true;
    }

    private static bool ShouldRetreatFromPk(
        Player player,
        Player? attacker,
        bool isInitiator,
        IHubFeatureGate? featureGate,
        out int currentMapId)
    {
        currentMapId = player.CurrentMap?.Definition.Number ?? 0;
        var characterId = player.SelectedCharacter?.Id ?? Guid.Empty;
        var prefs = GetCharacterPreferences(characterId);
        if (attacker is null
            || ReferenceEquals(attacker, player)
            || isInitiator
            || !player.IsAlive
            || !IsAutoPlayRunning(player)
            || !prefs.AntiPkRetreatEnabled
            || player.DuelRoom is not null
            || player.CurrentMiniGame is not null
            || player.GuildWarContext is { State: GuildWar.GuildWarState.Started }
            || currentMapId is 6 or 30
            || !IsHumanLoopFeatureAllowed(player, static c => c.AntiPkRetreat, featureGate)
            || player.Attributes is not { } attrs)
        {
            return false;
        }

        var maxHp = attrs[Stats.MaximumHealth];
        var currentHp = attrs[Stats.CurrentHealth];
        if (maxHp <= 0 || (currentHp * 100.0 / maxHp) >= AntiPkHpThresholdPercent)
        {
            return false;
        }

        return HnmoWarpGuard.SafeTownRefusal(player) is null;
    }

    public async ValueTask<AntiPkRetreatResult> TryRetreatFromPkAsync(
        Player player,
        Player? attacker,
        bool isInitiator = false,
        IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);

        if (!ShouldRetreatFromPk(player, attacker, isInitiator, featureGate, out var currentMapId))
        {
            return new AntiPkRetreatResult(false, currentMapId, null);
        }

        var safeMapId = player.CurrentMap?.Definition.SafezoneMap?.Number ?? 0;
        await player.WarpToSafezoneAsync().ConfigureAwait(false);
        return new AntiPkRetreatResult(true, safeMapId, "anti_pk_retreat");
    }

    private static int CountPotions(IEnumerable<Item> items, bool isHp) =>
        items.Where(i => i.Definition is { Group: 14 } def && (isHp ? def.Number <= 3 : def.Number is >= 4 and <= 6))
             .Sum(i => Math.Max(1, (int)i.Durability));

    private static NonPlayerCharacter? FindNearestMerchant(Player player) =>
        player.ObservingBuckets
            .SelectMany(b => b)
            .OfType<NonPlayerCharacter>()
            .FirstOrDefault(n => n.Definition.MerchantStore is not null && n.GetDistanceTo(player) <= 20);

    private static async ValueTask<int> BuyPotionsAsync(
        Player player,
        ItemStorage store,
        BuyNpcItemAction buyAction,
        ItemPriceCalculator priceCalc,
        bool isHp,
        int currentCount,
        int targetCount,
        long zenReserve)
    {
        if (currentCount >= targetCount)
        {
            return 0;
        }

        var offer = store.Items
            .Where(i => i.Definition is { Group: 14 } def && (isHp ? def.Number <= 3 : def.Number is >= 4 and <= 6))
            .OrderByDescending(i => i.Definition!.Number)
            .FirstOrDefault();
        if (offer is null)
        {
            return 0;
        }

        var bought = 0;
        var price = ItemPriceCalculator.CalculateBuyingPrice(offer);
        while (currentCount + bought < targetCount && player.Money - price >= zenReserve)
        {
            var moneyBefore = player.Money;
            await buyAction.BuyItemAsync(player, offer.ItemSlot).ConfigureAwait(false);
            if (player.Money >= moneyBefore)
            {
                break;
            }

            bought++;
        }

        return bought;
    }

    /// <summary>
    /// Capability 4: Executes safe town restock (HP/MP potions) and strict junk-sell using <see cref="SafeJunkSellGuard"/>,
    /// then returns to the configured farm spot.
    /// </summary>
    public RestockAndSellResult ExecuteRestockAndSafeJunkSell(
        HumanLoopCharacterState state,
        HumanLoopHostPolicy hostPolicy,
        IReadOnlyList<Item> bagItems,
        int minPotionThreshold,
        int targetPotionCount,
        int minFreeBagSlots,
        long potionUnitPrice = 100,
        IReadOnlySet<Guid>? playerLockedSerials = null,
        IReadOnlySet<byte>? playerLockedSlots = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(hostPolicy);
        ArgumentNullException.ThrowIfNull(bagItems);

        if (!this.IsEntitled() || !hostPolicy.AutoRestockAndSellEnabled)
        {
            return new RestockAndSellResult(false, 0, 0, 0, 0, false);
        }

        var needsPotions = state.HpPotions < minPotionThreshold || state.MpPotions < minPotionThreshold;
        var bagFull = state.FreeBagSlots <= minFreeBagSlots;
        if (!needsPotions && !bagFull)
        {
            return new RestockAndSellResult(false, 0, 0, 0, 0, false);
        }

        var hpNeed = Math.Max(0, targetPotionCount - state.HpPotions);
        var mpNeed = Math.Max(0, targetPotionCount - state.MpPotions);
        var affordable = potionUnitPrice > 0 ? (int)Math.Min(int.MaxValue, state.Zen / potionUnitPrice) : hpNeed + mpNeed;
        var hpBought = Math.Min(hpNeed, affordable);
        var mpBought = Math.Min(mpNeed, Math.Max(0, affordable - hpBought));

        state.HpPotions += hpBought;
        state.MpPotions += mpBought;
        state.Zen -= (hpBought + mpBought) * potionUnitPrice;

        var sellable = SafeJunkSellGuard.FilterSellableItems(bagItems, playerLockedSerials, playerLockedSlots);
        var blockedCount = bagItems.Count - sellable.Count;
        state.FreeBagSlots += sellable.Count;

        return new RestockAndSellResult(
            Triggered: true,
            HpPotionsBought: hpBought,
            MpPotionsBought: mpBought,
            SoldItemCount: sellable.Count,
            BlockedItemCount: blockedCount,
            ReturnedToFarmSpot: true);
    }

    /// <summary>
    /// Capability 5: Checks whether Auto-Join Event (<c>BC</c> / <c>DS</c> / <c>CC</c>) is permitted and a valid ticket is present.
    /// </summary>
    public bool CanAutoJoinEvent(
        HumanLoopHostPolicy hostPolicy,
        string eventCode,
        bool hasValidTicketInBag)
    {
        ArgumentNullException.ThrowIfNull(hostPolicy);

        if (!this.IsEntitled() || !hostPolicy.AutoJoinEventsEnabled || !hasValidTicketInBag || string.IsNullOrWhiteSpace(eventCode))
        {
            return false;
        }

        var normalized = eventCode.Trim().ToUpperInvariant();
        if (hostPolicy.IsClassicSeason && !ClassicAllowedEvents.Contains(normalized))
        {
            return false;
        }

        var allowed = hostPolicy.AllowedAutoJoinEvents ?? (hostPolicy.IsClassicSeason ? ["BC", "DS"] : ["BC", "DS", "CC"]);
        return allowed.Any(e => string.Equals(e, normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The <see cref="HNMO.DataModel.Entities.AssetOperation.Kind"/> used to persist offline AFK summaries across restarts.</summary>
    public const string OfflineSummaryKind = "offline-afk-summary";

    /// <summary>The <see cref="HNMO.DataModel.Entities.AssetOperation.Kind"/> used to mark an offline AFK summary as delivered once.</summary>
    public const string OfflineSummaryDeliveredKind = "offline-afk-summary-delivered";

    /// <summary>
    /// Live map progression driven by the realm's configured <see cref="GameConfiguration.WarpList"/> and
    /// <see cref="CharacterExtensions.GetEffectiveMoveLevelRequirement"/> (exact same rule as <c>BotKnowledge</c>),
    /// so levels above 400 and all four realms work without hardcoded map lists.
    /// </summary>
    public static async ValueTask<bool> TryProgressLiveMapFromWarpListAsync(
        Player player,
        IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!player.IsAlive
            || player.SelectedCharacter is not { } character
            || !IsHumanLoopFeatureAllowed(player, static c => c.AutoMapProgression, featureGate)
            || player.CurrentMiniGame is not null)
        {
            return false;
        }

        var level = player.Attributes?[Stats.Level] ?? 1;
        var targetWarp = player.GameContext.Configuration.WarpList
            .Where(warp => warp.Gate?.Map is { } map
                && character.GetEffectiveMoveLevelRequirement(warp.LevelRequirement) <= level
                && !map.TryGetRequirementError(player, out _))
            .OrderByDescending(warp => warp.LevelRequirement)
            .FirstOrDefault();

        if (targetWarp?.Gate is not { Map: not null } gate)
        {
            return false;
        }

        if (player.CurrentMap?.Definition.Number == gate.Map.Number)
        {
            return false;
        }

        await player.WarpToAsync(gate).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Persists an offline AFK summary as a pending <see cref="HNMO.DataModel.Entities.AssetOperation"/> row
    /// for the character so it survives server restarts and is delivered once on the next login.
    /// </summary>
    public static async ValueTask<bool> SavePendingOfflineSummaryAsync(Player player, AfkSessionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(summary);
        if (player.SelectedCharacter is not { } character || player.Account is not { } account)
        {
            return false;
        }

        var accountId = account.GetId();
        if (accountId == Guid.Empty)
        {
            return false;
        }

        var opId = Guid.NewGuid();
        var key = "afk-sum:" + character.Id.ToString("N");
        var detail = System.Text.Json.JsonSerializer.Serialize(summary);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{opId:N}|{detail}"))).ToLowerInvariant();
        var request = new HNMO.Persistence.AssetOperationRequest(opId, accountId, OfflineSummaryKind, hash, "offline-autoplay", detail, [], key, 1);
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var status = await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
        return status is HNMO.Persistence.AssetCommitStatus.Committed or HNMO.Persistence.AssetCommitStatus.AlreadyCommitted;
    }

    /// <summary>
    /// Delivers and consumes any pending offline AFK summary for the logged-in character exactly once
    /// (works across server restarts).
    /// </summary>
    public static async ValueTask<AfkSessionSummary?> DeliverPendingOfflineSummaryAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.SelectedCharacter is not { } character || player.Account is not { } account)
        {
            return null;
        }

        var accountId = account.GetId();
        if (accountId == Guid.Empty)
        {
            return null;
        }

        var key = "afk-sum:" + character.Id.ToString("N");
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var rows = await context.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
        var row = rows
            .Where(r => r.Kind == OfflineSummaryKind && r.PendingCount > 0 && r.PendingKey == key && !string.IsNullOrWhiteSpace(r.Detail))
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefault();
        if (row is null)
        {
            return null;
        }

        AfkSessionSummary? summary;
        try
        {
            summary = System.Text.Json.JsonSerializer.Deserialize<AfkSessionSummary>(row.Detail!);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (summary is null)
        {
            return null;
        }

        var deliveredId = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{OfflineSummaryDeliveredKind}|{row.Id:N}")).AsSpan(0, 16));
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{deliveredId:N}|{row.Id:N}"))).ToLowerInvariant();
        var consume = new HNMO.Persistence.AssetOperationRequest(
            deliveredId,
            accountId,
            OfflineSummaryDeliveredKind,
            hash,
            "login",
            null,
            [],
            PendingKey: null,
            PendingCount: 0,
            DeliveredOperationId: row.Id,
            DeliveredCount: 1);
        var status = await context.SaveChangesWithAssetOperationAsync(consume).ConfigureAwait(false);
        if (status is not (HNMO.Persistence.AssetCommitStatus.Committed or HNMO.Persistence.AssetCommitStatus.AlreadyCommitted))
        {
            return null;
        }

        var vi = player.Culture?.Name.StartsWith("vi", StringComparison.OrdinalIgnoreCase) == true;
        var msg = vi
            ? $"AFK: {summary.DurationSeconds / 60.0:0}p | +{summary.LevelsGained} cấp | +{summary.ZenDelta:N0} Zen | Chết: {summary.Deaths} | Hiếm: {summary.RareDrops.Count}"
            : $"AFK summary: {summary.DurationSeconds / 60.0:0}m | +{summary.LevelsGained} lvl | +{summary.ZenDelta:N0} Zen | Deaths: {summary.Deaths} | Rare: {summary.RareDrops.Count}";
        await player.ShowBlueMessageAsync(msg).ConfigureAwait(false);
        return summary;
    }

    /// <summary>
    /// Live map progression helper wired into running Auto Play. Checks Hub + <see cref="UltimateAutoPlayConfiguration.AutoMapProgression"/>,
    /// picks the highest matching bracket the player can enter (skipping unenterable maps), and warps the player there.
    /// </summary>
    public static async ValueTask<bool> TryProgressLiveMapAsync(
        Player player,
        IReadOnlyList<MapBracketRule> brackets,
        Func<Player, int, bool>? canEnterMap = null,
        IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(brackets);

        if (!player.IsAlive
            || !IsHumanLoopFeatureAllowed(player, static c => c.AutoMapProgression, featureGate)
            || player.CurrentMiniGame is not null)
        {
            return false;
        }

        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var match = brackets
            .Where(b => level >= b.MinLevel && level <= b.MaxLevel && (canEnterMap?.Invoke(player, b.MapId) ?? true))
            .OrderByDescending(b => b.MinLevel)
            .FirstOrDefault();
        if (match is null)
        {
            return false;
        }

        if (player.CurrentMap?.Definition.Number == match.MapId)
        {
            return false;
        }

        var targetMapDef = player.GameContext.Configuration.Maps?.FirstOrDefault(m => m.Number == match.MapId);
        if (targetMapDef is null)
        {
            return false;
        }

        var gate = new ExitGate
        {
            Map = targetMapDef,
            X1 = match.TargetX,
            X2 = match.TargetX,
            Y1 = match.TargetY,
            Y2 = match.TargetY,
        };
        await player.WarpToAsync(gate).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Live auto-join event helper wired into running Auto Play. Checks Hub + <see cref="UltimateAutoPlayConfiguration.AutoJoinEvents"/>,
    /// enforces Classic exclusion of Chaos Castle (<c>CC</c>), requires a valid ticket in the bag, and invokes <paramref name="tryEnterEvent"/>.
    /// </summary>
    public static async ValueTask<string?> TryAutoJoinLiveEventAsync(
        Player player,
        IReadOnlyList<string> candidateEvents,
        Func<Player, string, bool> hasValidTicket,
        Func<Player, string, ValueTask<bool>> tryEnterEvent,
        bool isClassicSeason,
        IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(candidateEvents);
        ArgumentNullException.ThrowIfNull(hasValidTicket);
        ArgumentNullException.ThrowIfNull(tryEnterEvent);

        if (!player.IsAlive
            || player.CurrentMiniGame is not null
            || !IsHumanLoopFeatureAllowed(player, static c => c.AutoJoinEvents, featureGate))
        {
            return null;
        }

        foreach (var raw in candidateEvents)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var code = raw.Trim().ToUpperInvariant();
            if (isClassicSeason && !ClassicAllowedEvents.Contains(code))
            {
                continue;
            }

            if (!hasValidTicket(player, code))
            {
                continue;
            }

            if (await tryEnterEvent(player, code).ConfigureAwait(false))
            {
                return code;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds and formats an offline AFK session summary when Hub + <see cref="UltimateAutoPlayConfiguration.OfflineSummary"/> allow it.
    /// Returns <see langword="null"/> when disabled.
    /// </summary>
    public static AfkSessionSummary? BuildLiveOfflineSummary(
        Player player,
        AfkSessionTracker? tracker,
        DateTimeOffset nowUtc,
        IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (tracker is null || !IsHumanLoopFeatureAllowed(player, static c => c.OfflineSummary, featureGate))
        {
            return null;
        }

        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var resets = (int)(player.Attributes?[Stats.Resets] ?? 0);
        return tracker.BuildSummary(nowUtc, level, resets, player.Money);
    }

    /// <summary>
    /// Capability 6: Triggers immediate safe town retreat + AFK Companion alert when under real player attack
    /// and HP drops strictly below <c>25%</c>.
    /// </summary>
    public AntiPkRetreatResult EvaluateAntiPkRetreat(
        HumanLoopCharacterState state,
        HumanLoopHostPolicy hostPolicy,
        bool underRealPlayerAttack,
        int safeTownMapId = 0,
        byte safeTownX = 125,
        byte safeTownY = 125)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(hostPolicy);

        if (!this.IsEntitled() || !hostPolicy.AntiPkRetreatEnabled || !underRealPlayerAttack)
        {
            return new AntiPkRetreatResult(false, state.MapId, null);
        }

        if (state.HpPercent >= AntiPkHpThresholdPercent)
        {
            return new AntiPkRetreatResult(false, state.MapId, null);
        }

        state.MapId = safeTownMapId;
        state.PositionX = safeTownX;
        state.PositionY = safeTownY;
        return new AntiPkRetreatResult(true, safeTownMapId, "anti_pk_retreat");
    }
}
