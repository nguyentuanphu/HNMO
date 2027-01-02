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
    long ZenDelta,
    IReadOnlyList<string>? Notes = null);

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
    private readonly List<string> _notes = [];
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

    /// <summary>Records a unique informational note for the offline summary card.</summary>
    public void RecordNote(string note)
    {
        if (!string.IsNullOrWhiteSpace(note))
        {
            var trimmed = note.Trim();
            if (!this._notes.Contains(trimmed, StringComparer.Ordinal))
            {
                this._notes.Add(trimmed);
            }
        }
    }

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
            ZenDelta: currentZen - this._initialZen,
            Notes: this._notes.Count > 0 ? this._notes.ToList() : null);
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
/// Per-character preferences for Human-Like AutoPlay. OFF with no saved split by default; only the summary after coming
/// back, which every player got before there was a choice, stays ON until the player switches it off.
/// </summary>
public sealed record CharacterHumanLoopPreferences(
    bool AutoStatEnabled = false,
    StatAllocationSplit? SavedStatSplit = null,
    bool AntiPkRetreatEnabled = false,
    bool AutoMapProgressionEnabled = false,
    bool AutoJoinEventsEnabled = false,
    bool AutoResetEnabled = false,
    bool AfkSummaryEnabled = true,
    int AutoResetStopAt = 0,
    int RetreatBelowHpPercent = 0,
    bool ReturnAfterDeath = false,
    bool? TownTripForPotionsAndRepair = null,
    int AutoStopMinutes = 0,
    bool JewelsToVault = false,
    bool UseSdPotion = false)
{
    /// <summary>Default preferences: no stat split saved and everything OFF, except the summary after coming back.</summary>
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
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> LastAutoResetStopNotice = new();
    private static readonly TimeSpan PvpInitiatorWindow = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Computes the effective auto-reset stop limit from the host limit and the player's own limit
    /// (<c>0</c> = no limit for either side; returns the lower positive limit, or <c>0</c> if neither is set).
    /// </summary>
    public static int ResolveEffectiveAutoResetLimit(int hostLimit, int playerStopAt)
    {
        var host = hostLimit > 0 ? hostLimit : 0;
        var player = playerStopAt > 0 ? playerStopAt : 0;
        if (host == 0)
        {
            return player;
        }

        if (player == 0)
        {
            return host;
        }

        return Math.Min(host, player);
    }

    /// <summary>
    /// Checks whether auto-reset should stop for <paramref name="currentResets"/> given the host limit and
    /// the player's own <c>autoResetStopAt</c> limit. Returns the lower limit and the reason
    /// (<c>"host_limit"</c> or <c>"player_limit"</c>).
    /// </summary>
    public static bool IsAutoResetLimitReached(int currentResets, int hostLimit, int playerStopAt, out int effectiveLimit, out string reason)
    {
        effectiveLimit = ResolveEffectiveAutoResetLimit(hostLimit, playerStopAt);
        reason = string.Empty;
        if (effectiveLimit <= 0 || currentResets < effectiveLimit)
        {
            return false;
        }

        var host = hostLimit > 0 ? hostLimit : 0;
        var player = playerStopAt > 0 ? playerStopAt : 0;
        reason = host > 0 && (player == 0 || host <= player) ? "host_limit" : "player_limit";
        return true;
    }

    /// <summary>Marks a stop notice as sent for this character and returns <c>true</c> only the first time.</summary>
    public static bool TryMarkAutoResetStopNotified(Guid characterId, int currentResets, int effectiveLimit, string reason)
    {
        if (characterId == Guid.Empty)
        {
            return false;
        }

        var token = $"{currentResets}:{effectiveLimit}:{reason}";
        while (true)
        {
            if (LastAutoResetStopNotice.TryGetValue(characterId, out var existing) && existing == token)
            {
                return false;
            }

            if (existing is null
                ? LastAutoResetStopNotice.TryAdd(characterId, token)
                : LastAutoResetStopNotice.TryUpdate(characterId, token, existing))
            {
                return true;
            }
        }
    }

    /// <summary>Clears the cached auto-reset stop notice so the player is notified again after changing limits.</summary>
    public static void ClearAutoResetStopNotice(Guid characterId)
    {
        if (characterId != Guid.Empty)
        {
            LastAutoResetStopNotice.TryRemove(characterId, out _);
        }
    }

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

        var (loadedOk, loaded) = LoadCharacterPreferencesFromStore(characterId, stateFilePath);
        if (!loadedOk)
        {
            return CharacterHumanLoopPreferences.DefaultOff;
        }

        var value = loaded ?? CharacterHumanLoopPreferences.DefaultOff;
        CharacterPrefs[scopeId] = value;
        return value;
    }

    /// <summary>Optional Hub feature gate override for unit tests.</summary>
    internal static IHubFeatureGate? HubFeatureGateOverrideForTests { get; set; }

    /// <summary>Gets whether the character wants the offline AFK summary (yes, until the player switches it off).</summary>
    public static bool IsCharacterAfkSummaryEnabled(Player player)
        => player.SelectedCharacter is { Id: var cid } && cid != Guid.Empty && GetCharacterPreferences(cid).AfkSummaryEnabled;

    /// <summary>
    /// Returns whether Auto Reset is allowed for <paramref name="player"/> (requires Hub gate <c>autoplay_human_loop</c>
    /// AND <see cref="PlugIns.ResetOptions.ResetOptionsPlugIn"/> enabled with <c>Delegated.Enabled</c>).
    /// </summary>
    public static bool IsAutoResetAllowed(Player player, IHubFeatureGate? featureGate = null)
    {
        if (player is null)
        {
            return false;
        }

        if (!(featureGate ?? HubFeatureGateOverrideForTests ?? HubFeatureGate.Default).IsFeatureAllowed(FeatureSwitchKey))
        {
            return false;
        }

        var resetPlugIn = PlugIns.ResetOptions.ResetOptionsPlugIn.Get(player.GameContext);
        if (resetPlugIn is null)
        {
            return false;
        }

        var cfg = resetPlugIn.GetEngine().Configuration;
        return cfg.Delegated.Enabled;
    }

    /// <summary>Sets and persists the per-character opt-in preferences per character and season. Returns <see langword="false"/> if persistence fails (without updating the cache).</summary>
    public static bool SetCharacterPreferences(Guid characterId, CharacterHumanLoopPreferences prefs, string? stateFilePath = null)
    {
        if (characterId == Guid.Empty)
        {
            return false;
        }

        var normalized = prefs ?? CharacterHumanLoopPreferences.DefaultOff;
        if (!SaveCharacterPreferencesToStore(characterId, normalized, stateFilePath))
        {
            return false;
        }

        CharacterPrefs[BuildPrefsScopeId(characterId)] = normalized;
        return true;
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

    private static (bool Loaded, CharacterHumanLoopPreferences? Value) LoadCharacterPreferencesFromStore(Guid characterId, string? stateFilePath)
    {
        try
        {
            var scopeId = BuildPrefsScopeId(characterId);
            var row = HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath)
                .LoadAll(PreferencesFeatureKey)
                .FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
            if (row is null || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                return (true, null);
            }

            return (true, System.Text.Json.JsonSerializer.Deserialize<CharacterHumanLoopPreferences>(row.PayloadJson, PrefsJsonOptions));
        }
        catch (Exception)
        {
            return (false, null);
        }
    }

    private static bool SaveCharacterPreferencesToStore(Guid characterId, CharacterHumanLoopPreferences prefs, string? stateFilePath)
    {
        try
        {
            var scopeId = BuildPrefsScopeId(characterId);
            var json = System.Text.Json.JsonSerializer.Serialize(prefs, PrefsJsonOptions);
            HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath)
                .UpsertBatch([new HnmoFeatureRow(PreferencesFeatureKey, scopeId, json, DateTime.UtcNow)], []);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Returns <see langword="true"/> only when Auto Play (<see cref="Stats.IsMuHelperActive"/>) is running for <paramref name="player"/>.</summary>
    public static bool IsAutoPlayRunning(Player player)
        => (player.Attributes?[Stats.IsMuHelperActive] ?? 0) > 0;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="player"/> must not be automatically moved to another map or event
    /// (dead, trading, in a shop/vault/mix window, already in an event or duel, or in a multi-member party).
    /// </summary>
    public static bool IsBlockedForAutoTravel(Player player)
        => !player.IsAlive
           || player.PlayerState.CurrentState != PlayerState.EnteredWorld
           || player.OpenedNpc is not null
           || player.BackupInventory is not null
           || player.CurrentMiniGame is not null
           || player.DuelRoom is not null
           || player.Party is { PartyList.Count: > 1 };

    /// <summary>Checks whether <paramref name="player"/> carries a valid entry ticket for <paramref name="eventCode"/> (<c>BC</c>, <c>DS</c>, or <c>CC</c>).</summary>
    public static bool HasEventTicketInBag(Player player, string eventCode)
    {
        if (player.Inventory is null)
        {
            return false;
        }

        return eventCode switch
        {
            "BC" => player.Inventory.Items.Any(i => i.Definition is { Group: 13, Number: 18 }),
            "DS" => player.Inventory.Items.Any(i => i.Definition is { Group: 14, Number: 19 }),
            "CC" => player.Inventory.Items.Any(i => i.Definition is { Group: 13, Number: 29 }),
            _ => false,
        };
    }

    /// <summary>Attempts to enter a scheduled <c>BC</c>, <c>DS</c>, or <c>CC</c> mini-game using a matching ticket in the bag.</summary>
    public static async ValueTask<bool> TryEnterScheduledMiniGameAsync(Player player, string eventCode)
    {
        if (player.Inventory is null || player.SelectedCharacter?.CharacterClass is null)
        {
            return false;
        }

        var (miniGameType, ticket) = eventCode switch
        {
            "BC" => (MiniGameType.BloodCastle, player.Inventory.Items.FirstOrDefault(i => i.Definition is { Group: 13, Number: 18 })),
            "DS" => (MiniGameType.DevilSquare, player.Inventory.Items.FirstOrDefault(i => i.Definition is { Group: 14, Number: 19 })),
            "CC" => (MiniGameType.ChaosCastle, player.Inventory.Items.FirstOrDefault(i => i.Definition is { Group: 13, Number: 29 })),
            _ => (MiniGameType.Undefined, null),
        };
        if (miniGameType == MiniGameType.Undefined || ticket is null)
        {
            return false;
        }

        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var isSpecial = player.SelectedCharacter.IsSpecialCharacter();
        var def = player.GameContext.Configuration.MiniGameDefinitions
            .FirstOrDefault(d => d.Type == miniGameType
                && d.Entrance is not null
                && level >= (isSpecial ? d.MinimumSpecialCharacterLevel : d.MinimumCharacterLevel)
                && level <= (isSpecial ? d.MaximumSpecialCharacterLevel : d.MaximumCharacterLevel));
        if (def is null)
        {
            return false;
        }

        var action = new PlayerActions.MiniGames.EnterMiniGameAction();
        await action.TryEnterMiniGameAsync(player, miniGameType, def.GameLevel, ticket.ItemSlot).ConfigureAwait(false);
        return player.CurrentMiniGame is not null;
    }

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

        if (!(featureGate ?? HubFeatureGateOverrideForTests ?? HubFeatureGate.Default).IsFeatureAllowed(FeatureSwitchKey))
        {
            return false;
        }

        var cfg = UltimateAutoPlayPlugIn.Get(player.GameContext)?.Configuration;
        if (cfg is not { Enabled: true })
        {
            return false;
        }

        var vip = HNMO.GameLogic.PlugIns.Vip.VipPlugIn.ArePerksAllowed(player.GameContext) ? (int)(player.Attributes?[Stats.IsVip] ?? 0) : 0;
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
        bool alreadyHoldingPersistenceLock = false,
        bool buyHp = true,
        bool buyMp = true)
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
                .Where(i => i.ItemSlot > DataModel.InventoryConstants.LastEquippableItemSlotIndex
                    && i.ItemSlot < DataModel.InventoryConstants.FirstStoreItemSlotIndex)
                .ToList();
            var hpCount = CountPotions(backpackItems, isHp: true);
            var mpCount = CountPotions(backpackItems, isHp: false);
            var needsPotions = (buyHp && hpCount < minPotionThreshold) || (buyMp && mpCount < minPotionThreshold);
            var freeSlots = inventory.FreeSlots.Count(slot => slot < DataModel.InventoryConstants.FirstStoreItemSlotIndex);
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
                    if (buyHp)
                    {
                        hpBought = await BuyPotionsAsync(player, store, buyAction, priceCalc, isHp: true, hpCount, targetPotionCount, zenReserve).ConfigureAwait(false);
                    }

                    if (buyMp)
                    {
                        mpBought = await BuyPotionsAsync(player, store, buyAction, priceCalc, isHp: false, mpCount, targetPotionCount, zenReserve).ConfigureAwait(false);
                    }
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
            () => ExecuteScheduledRetreatAsync(player, characterId),
            System.Threading.CancellationToken.None);

        return true;
    }

    internal static async Task ExecuteScheduledRetreatAsync(Player player, Guid characterId)
    {
        try
        {
            if (player.PlayerState.CurrentState == PlayerState.EnteredWorld
                && player.IsAlive
                && HnmoWarpGuard.SafeTownRefusal(player) is null)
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
        if (IsBlockedForAutoTravel(player)
            || player.SelectedCharacter is not { } character
            || !IsHumanLoopFeatureAllowed(player, static c => c.AutoMapProgression, featureGate)
            || !GetCharacterPreferences(character.Id).AutoMapProgressionEnabled)
        {
            return false;
        }

        var level = player.Attributes?[Stats.Level] ?? 1;
        var targetWarp = player.GameContext.Configuration.WarpList
            .Where(warp => warp.Gate?.Map is { } map
                && character.GetEffectiveMoveLevelRequirement(warp.LevelRequirement) <= level
                && warp.Costs <= player.Money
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

        if (targetWarp.Costs > 0 && !player.TryRemoveMoney(targetWarp.Costs))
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
        if (summary.Notes is { Count: > 0 } notes)
        {
            var localizedNotes = notes.Select(note => string.Equals(note, "vault_locked_jewels_kept", StringComparison.Ordinal)
                ? (vi ? "Rương đang khoá PIN; ngọc được giữ trong túi." : "Vault is PIN-locked; jewels were kept in the bag.")
                : note);
            msg += " | " + string.Join(" | ", localizedNotes);
        }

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
            || !GetCharacterPreferences(player.SelectedCharacter?.Id ?? Guid.Empty).AutoMapProgressionEnabled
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

        if (IsBlockedForAutoTravel(player)
            || !IsHumanLoopFeatureAllowed(player, static c => c.AutoJoinEvents, featureGate)
            || !GetCharacterPreferences(player.SelectedCharacter?.Id ?? Guid.Empty).AutoJoinEventsEnabled)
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
}
