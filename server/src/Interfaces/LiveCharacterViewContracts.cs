// <copyright file="LiveCharacterViewContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Threading;

/// <summary>
/// Per-part feature names used by the host-configurable VIP gate for live character view.
/// </summary>
public static class LiveViewParts
{
    /// <summary>Character stats, bag grid, and recent loot feed.</summary>
    public const string StatsLoot = "statsLoot";

    /// <summary>2D mini-map snapshot (terrain/dots/monsters/drops).</summary>
    public const string Minimap = "minimap";

    /// <summary>3D raw binary spectator watch-live stream.</summary>
    public const string WatchLive = "watchLive";

    /// <summary>Safe offline controls (<c>stop_offlevel</c>, <c>return_to_town</c>, <c>toggle_pickup</c>).</summary>
    public const string Controls = "controls";

    /// <summary>Alert push subscriptions and events.</summary>
    public const string Push = "push";
}

/// <summary>
/// Canonical alert event types emitted by live character view monitoring.
/// </summary>
public enum LiveAlertEventType
{
    /// <summary>The character died during an offline session.</summary>
    Died,

    /// <summary>The character was killed by another player (PK).</summary>
    PkKilled,

    /// <summary>The character's inventory bag reached full capacity.</summary>
    BagFull,

    /// <summary>A rare, excellent, ancient, or jewel item was picked up.</summary>
    RareDrop,

    /// <summary>The offline leveling session disconnected or stopped unexpectedly.</summary>
    Disconnected,

    /// <summary>The estimated Zen runway dropped below 30 minutes (1800 seconds).</summary>
    OfflineTimeEnding,

    /// <summary>The character reached a new level.</summary>
    LevelUp,

    /// <summary>The character stopped because it ran out of Zen or an error occurred.</summary>
    Stopped,

    /// <summary>The healing potions of the character are nearly used up.</summary>
    PotionsLow,

    /// <summary>The VIP membership of the account ends within a day.</summary>
    VipEnding,
}

/// <summary>
/// Canonical machine-readable error codes for live character view APIs.
/// </summary>
public static class LiveErrorCodes
{
    /// <summary>Caller is not authenticated with a Google-verified session in this session.</summary>
    public const string GoogleAuthRequired = "google_auth_required";

    /// <summary>Account VIP level is below the host-configured requirement for this part.</summary>
    public const string VipTierRequired = "vip_tier_required";

    /// <summary>The host's Hub licence does not include the <c>ultimate-autoplay:live-view</c> add-on.</summary>
    public const string FeatureNotLicensed = "feature_not_licensed";

    /// <summary>The host has disabled live character view.</summary>
    public const string LiveViewDisabled = "live_view_disabled";

    /// <summary>Controls are only allowed while the character is in <c>/offlevel</c> or <c>/offtrade</c>.</summary>
    public const string NotOfflevel = "not_offlevel";

    /// <summary>A destructive control requires explicit <c>confirm: true</c>.</summary>
    public const string ConfirmRequired = "confirm_required";

    /// <summary>The spectator cap per character or per realm has been reached.</summary>
    public const string SpectatorLimitReached = "spectator_limit_reached";

    /// <summary>The requested control action or filter value is invalid.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>The requested character was not found or is not owned by the caller.</summary>
    public const string CharacterNotFound = "character_not_found";

    /// <summary>The caller exceeded the control or stream rate limit.</summary>
    public const string RateLimited = "rate_limited";

    /// <summary>The push subscription endpoint is invalid or not on the allowlist.</summary>
    public const string InvalidPushEndpoint = "invalid_push_endpoint";

    /// <summary>The account or realm reached its push subscription cap.</summary>
    public const string SubscriptionLimitReached = "subscription_limit_reached";

    /// <summary>A control action is already running for this character.</summary>
    public const string ControlBusy = "control_busy";

    /// <summary>The control needs a living character.</summary>
    public const string CharacterDead = "character_dead";

    /// <summary>The control isn't possible while the character is in an event or a duel.</summary>
    public const string CharacterInEvent = "character_in_event";

    /// <summary>The live 3D binary spectator relay is not yet bridged on this host.</summary>
    public const string SpectatorStreamUnavailable = "spectator_stream_unavailable";
}

/// <summary>
/// Shared validation limits for live character view APIs and stores.
/// </summary>
public static class LiveCharacterViewLimits
{
    /// <summary>Maximum account login name length.</summary>
    public const int MaxLoginNameLength = 10;

    /// <summary>Maximum character name length.</summary>
    public const int MaxCharacterNameLength = 10;

    /// <summary>Maximum number of markers returned in a single 2D mini-map snapshot.</summary>
    public const int MaxMinimapMarkers = 250;

    /// <summary>Maximum simultaneous spectator/SSE streams per account per realm.</summary>
    public const int MaxStreamsPerAccount = 2;

    /// <summary>Checks whether <paramref name="realmKey"/> is one of the 4 canonical realm keys.</summary>
    /// <param name="realmKey">Candidate realm key.</param>
    /// <param name="canonical">Normalized canonical key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryNormalizeCanonicalRealm(string? realmKey, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return false;
        }

        switch (realmKey.Trim().ToLowerInvariant())
        {
            case HnmoSeasonInstance.SeasonSix:
                canonical = HnmoSeasonInstance.SeasonSix;
                return true;
            case HnmoSeasonInstance.SeasonNine:
                canonical = HnmoSeasonInstance.SeasonNine;
                return true;
            case HnmoSeasonInstance.Arena:
                canonical = HnmoSeasonInstance.Arena;
                return true;
            case HnmoSeasonInstance.Classic:
                canonical = HnmoSeasonInstance.Classic;
                return true;
            default:
                return false;
        }
    }
}

/// <summary>
/// Host-configurable live character view settings (every part defaults to VIP tier <c>1</c>; <c>0</c> = free).
/// </summary>
public sealed class LiveViewConfig
{
    /// <summary>Default maximum simultaneous spectators watching one character.</summary>
    public const int DefaultMaxSpectatorsPerCharacter = 2;

    /// <summary>Default maximum simultaneous spectators on one realm.</summary>
    public const int DefaultMaxSpectatorsPerRealm = 50;

    /// <summary>Default maximum duration of a single watch-live spectator session in seconds (10 minutes).</summary>
    public const int DefaultSpectatorMaxDurationSeconds = 600;

    /// <summary>Zen runway threshold in seconds (30 minutes) triggering <see cref="LiveAlertEventType.OfflineTimeEnding"/>.</summary>
    public const int OfflineTimeEndingThresholdSeconds = 1800;

    /// <summary>Gets or sets a value indicating whether live character view is enabled on this host.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether watching live events on the web is enabled on this host (OFF by default).</summary>
    public bool LiveEventsEnabled { get; set; }

    /// <summary>Gets or sets the minimum VIP tier required for <see cref="LiveViewParts.StatsLoot"/> (default <c>1</c>, <c>0</c> = free).</summary>
    public int StatsLootVipTier { get; set; } = 1;

    /// <summary>Gets or sets the minimum VIP tier required for <see cref="LiveViewParts.Minimap"/> (default <c>1</c>, <c>0</c> = free).</summary>
    public int MinimapVipTier { get; set; } = 1;

    /// <summary>Gets or sets the minimum VIP tier required for <see cref="LiveViewParts.WatchLive"/> (default <c>1</c>, <c>0</c> = free).</summary>
    public int WatchLiveVipTier { get; set; } = 1;

    /// <summary>Gets or sets the minimum VIP tier required for <see cref="LiveViewParts.Controls"/> (default <c>1</c>, <c>0</c> = free).</summary>
    public int ControlsVipTier { get; set; } = 1;

    /// <summary>Gets or sets the minimum VIP tier required for <see cref="LiveViewParts.Push"/> (default <c>1</c>, <c>0</c> = free).</summary>
    public int PushVipTier { get; set; } = 1;

    /// <summary>Gets or sets the maximum simultaneous spectators allowed per character (1–2 recommended).</summary>
    public int MaxSpectatorsPerCharacter { get; set; } = DefaultMaxSpectatorsPerCharacter;

    /// <summary>Gets or sets the maximum simultaneous spectators allowed per realm.</summary>
    public int MaxSpectatorsPerRealm { get; set; } = DefaultMaxSpectatorsPerRealm;

    /// <summary>Gets or sets the maximum duration in seconds of a spectator stream.</summary>
    public int SpectatorMaxDurationSeconds { get; set; } = DefaultSpectatorMaxDurationSeconds;

    /// <summary>Minimum allowed spectator session duration in seconds.</summary>
    public const int MinSpectatorDurationSeconds = 30;

    /// <summary>The longest frame of the watch-live stream; the game's packets have at most 65535 bytes.</summary>
    public const int MaxSpectatorFrameLength = 65_536;

    /// <summary>Maximum allowed spectator session duration in seconds (10 minutes).</summary>
    public const int MaxSpectatorDurationSeconds = 600;

    /// <summary>Maximum allowed simultaneous spectators per realm.</summary>
    public const int MaxAllowedSpectatorsPerRealm = 50;

    /// <summary>Returns a copy with all numeric bounds clamped to safe host limits.</summary>
    /// <returns>Normalized configuration snapshot.</returns>
    public LiveViewConfig Normalized() => new()
    {
        Enabled = this.Enabled,
        LiveEventsEnabled = this.LiveEventsEnabled,
        StatsLootVipTier = Math.Max(0, this.StatsLootVipTier),
        MinimapVipTier = Math.Max(0, this.MinimapVipTier),
        WatchLiveVipTier = Math.Max(0, this.WatchLiveVipTier),
        ControlsVipTier = Math.Max(0, this.ControlsVipTier),
        PushVipTier = Math.Max(0, this.PushVipTier),
        MaxSpectatorsPerCharacter = Math.Clamp(this.MaxSpectatorsPerCharacter, 1, 2),
        MaxSpectatorsPerRealm = Math.Clamp(this.MaxSpectatorsPerRealm, 1, MaxAllowedSpectatorsPerRealm),
        SpectatorMaxDurationSeconds = Math.Clamp(this.SpectatorMaxDurationSeconds, MinSpectatorDurationSeconds, MaxSpectatorDurationSeconds),
    };

    /// <summary>Returns the configured minimum VIP tier for <paramref name="part"/>.</summary>
    /// <param name="part">Part key from <see cref="LiveViewParts"/>.</param>
    /// <returns>The minimum VIP tier (<c>0</c> = free).</returns>
    public int RequiredVipTierFor(string part) => part switch
    {
        LiveViewParts.StatsLoot => Math.Max(0, this.StatsLootVipTier),
        LiveViewParts.Minimap => Math.Max(0, this.MinimapVipTier),
        LiveViewParts.WatchLive => Math.Max(0, this.WatchLiveVipTier),
        LiveViewParts.Controls => Math.Max(0, this.ControlsVipTier),
        LiveViewParts.Push => Math.Max(0, this.PushVipTier),
        _ => Math.Max(1, this.StatsLootVipTier),
    };
}

/// <summary>
/// Pure helper evaluating per-part VIP gating rules for live character view.
/// </summary>
public static class LiveVipGateRules
{
    /// <summary>Returns <see langword="true"/> when <paramref name="vipLevel"/> satisfies <paramref name="requiredTier"/>.</summary>
    /// <param name="vipLevel">The player's current VIP tier (<c>0</c> for non-VIP).</param>
    /// <param name="requiredTier">Host-configured minimum tier (<c>0</c> = free for all Google-authenticated players).</param>
    /// <returns><see langword="true"/> when access is granted.</returns>
    public static bool IsPartAllowed(int vipLevel, int requiredTier)
    {
        var effectiveRequired = Math.Max(0, requiredTier);
        return effectiveRequired == 0 || vipLevel >= effectiveRequired;
    }
}

/// <summary>
/// Live snapshot of a character's session state, Zen runway, and stats.
/// </summary>
/// <param name="CharacterName">Character name.</param>
/// <param name="Realm">Owning realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="Mode">Session mode (<c>offlevel</c>, <c>offtrade</c>, <c>online</c>, or <c>offline</c>).</param>
/// <param name="Level">Current regular level.</param>
/// <param name="MasterLevel">Current master level.</param>
/// <param name="MapId">Current map identifier.</param>
/// <param name="MapName">Current map display name.</param>
/// <param name="X">Current X tile coordinate.</param>
/// <param name="Y">Current Y tile coordinate.</param>
/// <param name="CurrentHealth">Current HP.</param>
/// <param name="MaxHealth">Maximum HP.</param>
/// <param name="CurrentMana">Current MP.</param>
/// <param name="MaxMana">Maximum MP.</param>
/// <param name="CurrentZen">Current Zen carried.</param>
/// <param name="PickupEnabled">Session-only pickup override flag.</param>
/// <param name="ExpGained">EXP gained during this offline session.</param>
/// <param name="ExpPerHour">Estimated EXP per hour over this session.</param>
/// <param name="ZenGained">Zen picked up during this session.</param>
/// <param name="ZenSpent">Zen spent on offline fees/repairs during this session.</param>
/// <param name="Kills">Monster kills recorded during this session.</param>
/// <param name="Deaths">Deaths recorded during this session.</param>
/// <param name="TimeRemainingSeconds">Estimated seconds remaining based on Zen runway, or <see langword="null"/> if unbounded.</param>
/// <param name="TimeRemainingSource">Source label for remaining time (always <c>zen_runway</c> for Zen-billed <c>/offlevel</c>).</param>
/// <param name="OfflineTimeEnding">Whether estimated runway is under 30 minutes (1800 seconds).</param>
/// <param name="UpdatedUtc">Snapshot timestamp in UTC.</param>
/// <param name="MapNameVi">Vietnamese map name.</param>
/// <param name="SessionId">Identifier of the session; the counted values start again with a new one.</param>
/// <param name="SessionStartedUtc">Start of the session.</param>
/// <param name="ActiveSeconds">Seconds in the world in this session.</param>
/// <param name="RareDrops">Rare items picked up in this session.</param>
/// <param name="IsAutoPlayActive">Whether the auto play fights for the character.</param>
/// <param name="HealingPotions">Healing potions left.</param>
/// <param name="ExperiencePercent">How much of the current level (or master level) is done, 0 to 100; <see langword="null"/> at the highest level.</param>
/// <param name="HuntingArea">Where the auto play of an offline character looks for monsters; <see langword="null"/>, if it doesn't.</param>
public sealed record LiveCharacterState(
    string CharacterName,
    string Realm,
    string Mode,
    int Level,
    int MasterLevel,
    int MapId,
    string MapName,
    byte X,
    byte Y,
    int CurrentHealth,
    int MaxHealth,
    int CurrentMana,
    int MaxMana,
    long CurrentZen,
    bool PickupEnabled,
    long ExpGained,
    double ExpPerHour,
    long ZenGained,
    long ZenSpent,
    int Kills,
    int Deaths,
    int? TimeRemainingSeconds,
    string TimeRemainingSource,
    bool OfflineTimeEnding,
    DateTimeOffset UpdatedUtc,
    string? MapNameVi = null,
    string? SessionId = null,
    DateTimeOffset? SessionStartedUtc = null,
    int ActiveSeconds = 0,
    int RareDrops = 0,
    bool IsAutoPlayActive = false,
    int HealingPotions = 0,
    double? ExperiencePercent = null,
    LiveHuntingArea? HuntingArea = null);

/// <summary>
/// The square in which the auto play looks for monsters.
/// </summary>
/// <param name="X">X coordinate of the centre.</param>
/// <param name="Y">Y coordinate of the centre.</param>
/// <param name="Range">Cells from the centre to each side.</param>
public sealed record LiveHuntingArea(byte X, byte Y, int Range);

/// <summary>
/// Full rendering metadata for one item inside the live bag grid or loot feed.
/// </summary>
/// <param name="Slot">Inventory slot index (0–11 equipped, 12–75 bag grid, -1 for loot feed).</param>
/// <param name="GridX">0-based column inside the 8x8 bag grid (or -1 if not in bag).</param>
/// <param name="GridY">0-based row inside the 8x8 bag grid (or -1 if not in bag).</param>
/// <param name="Width">Item width in grid cells.</param>
/// <param name="Height">Item height in grid cells.</param>
/// <param name="Group">Item group number.</param>
/// <param name="Index">Item index number within its group.</param>
/// <param name="Level">Upgrade level (+0 to +15).</param>
/// <param name="Durability">Current durability.</param>
/// <param name="MaxDurability">Maximum durability.</param>
/// <param name="HasSkill">Whether the item grants a weapon skill.</param>
/// <param name="HasLuck">Whether the item has Luck.</param>
/// <param name="OptionLevel">Additional option level (+4 to +28 encoded as 1..7).</param>
/// <param name="ExcellentFlags">Bitmask of excellent options.</param>
/// <param name="AncientSet">Ancient set name or identifier, if any.</param>
/// <param name="AncientBonus">Ancient bonus level/tier, if any.</param>
/// <param name="HarmonyOption">Jewel of Harmony option description, if any.</param>
/// <param name="SocketCount">Number of sockets on the item.</param>
/// <param name="SocketOptions">Socket option descriptions.</param>
/// <param name="IsJewel">Whether the item is a jewel/stone.</param>
/// <param name="Rarity">Normalized rarity (<c>normal</c>, <c>magic</c>, <c>jewel</c>, <c>excellent</c>, <c>ancient</c>, <c>rare</c>).</param>
/// <param name="NameEn">English item name.</param>
/// <param name="NameVi">Vietnamese item name.</param>
/// <param name="Options">Human-readable option labels.</param>
/// <param name="Serial">Unique item serial string, if assigned.</param>
/// <param name="DataPack">Owning realm data pack key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="IsStackable">Whether several pieces are in one item; its durability is their number.</param>
public sealed record LiveItemSnapshot(
    int Slot,
    int GridX,
    int GridY,
    int Width,
    int Height,
    int Group,
    int Index,
    int Level,
    int Durability,
    int MaxDurability,
    bool HasSkill,
    bool HasLuck,
    int OptionLevel,
    int ExcellentFlags,
    string? AncientSet,
    int AncientBonus,
    string? HarmonyOption,
    int SocketCount,
    IReadOnlyList<string> SocketOptions,
    bool IsJewel,
    string Rarity,
    string NameEn,
    string NameVi,
    IReadOnlyList<string> Options,
    string? Serial,
    string DataPack,
    bool IsStackable = false);

/// <summary>
/// Live snapshot of a character's 8x8 inventory bag grid with real artwork rendering metadata.
/// </summary>
/// <param name="Cols">Grid columns (8).</param>
/// <param name="Rows">Grid rows (8).</param>
/// <param name="UsedSlots">Occupied cells in the 8x8 grid.</param>
/// <param name="TotalSlots">Total cells (64).</param>
/// <param name="Full">Whether no free slot remains.</param>
/// <param name="Items">Items placed in the bag grid.</param>
public sealed record LiveBagSnapshot(
    int Cols,
    int Rows,
    int UsedSlots,
    int TotalSlots,
    bool Full,
    IReadOnlyList<LiveItemSnapshot> Items);

/// <summary>
/// One entry in the bounded 200-entry recent loot ring buffer.
/// </summary>
/// <param name="TimestampUtc">UTC pickup timestamp.</param>
/// <param name="FilterTags">Matching filter flags (<c>rare</c>, <c>excellent</c>, <c>ancient</c>, <c>jewels</c>).</param>
/// <param name="Item">Full item rendering snapshot.</param>
/// <param name="Sequence">The number of the entry within the session of the character.</param>
public sealed record LiveLootEntry(
    DateTimeOffset TimestampUtc,
    IReadOnlyList<string> FilterTags,
    LiveItemSnapshot Item,
    long Sequence = 0);

/// <summary>
/// 2D mini-map entity marker.
/// </summary>
/// <param name="Kind">Entity kind (<c>player</c>, <c>monster</c>, <c>drop</c>, or <c>npc</c>).</param>
/// <param name="X">Tile X coordinate.</param>
/// <param name="Y">Tile Y coordinate.</param>
/// <param name="Label">Optional short display label.</param>
/// <param name="LabelVi">Vietnamese label, when it differs.</param>
public sealed record LiveMinimapMarker(string Kind, byte X, byte Y, string? Label, string? LabelVi = null);

/// <summary>
/// 2D mini-map JSON snapshot (used for mini-map rendering only; 3D watch-live uses raw binary frames).
/// </summary>
/// <param name="MapId">Map identifier.</param>
/// <param name="MapName">Map display name.</param>
/// <param name="CenterX">Character tile X coordinate.</param>
/// <param name="CenterY">Character tile Y coordinate.</param>
/// <param name="Markers">Nearby markers.</param>
/// <param name="UpdatedUtc">Snapshot timestamp in UTC.</param>
/// <param name="MapNameVi">Vietnamese map name.</param>
public sealed record LiveMinimapSnapshot(
    int MapId,
    string MapName,
    byte CenterX,
    byte CenterY,
    IReadOnlyList<LiveMinimapMarker> Markers,
    DateTimeOffset UpdatedUtc,
    string? MapNameVi = null);

/// <summary>
/// One day's aggregated offline farming history (capped at 30 days, keyed by Sydney calendar date).
/// </summary>
/// <param name="DateSydney">Calendar date in <c>yyyy-MM-dd</c> (Australia/Sydney).</param>
/// <param name="ExpGained">Total EXP gained.</param>
/// <param name="ZenGained">Total Zen gained.</param>
/// <param name="ZenSpent">Total Zen spent.</param>
/// <param name="Kills">Total kills.</param>
/// <param name="Deaths">Total deaths.</param>
/// <param name="RareDrops">Total rare/excellent/ancient/jewel drops picked up.</param>
/// <param name="ActiveSeconds">Total tracked active offline seconds.</param>
public sealed record LiveDailyHistoryEntry(
    string DateSydney,
    long ExpGained,
    long ZenGained,
    long ZenSpent,
    int Kills,
    int Deaths,
    int RareDrops,
    int ActiveSeconds);

/// <summary>
/// Request payload for a safe offline character control action.
/// </summary>
/// <param name="Action">Control action (<c>stop_offlevel</c>, <c>return_to_town</c>, or <c>toggle_pickup</c>).</param>
/// <param name="Confirm">Required <see langword="true"/> for <c>stop_offlevel</c> and <c>return_to_town</c>.</param>
/// <param name="PickupEnabled">Optional explicit value for <c>toggle_pickup</c>; toggles current state when omitted.</param>
public sealed record LiveControlRequest(string Action, bool Confirm = false, bool? PickupEnabled = null);

/// <summary>
/// Result of executing a safe offline character control action.
/// </summary>
/// <param name="Accepted">Whether the control succeeded.</param>
/// <param name="StatusCode">Recommended HTTP status code.</param>
/// <param name="ErrorCode">Machine-readable error code when rejected, or <see langword="null"/>.</param>
/// <param name="PickupEnabled">Resulting session-only pickup flag.</param>
/// <param name="Stopped">Whether the offline session was stopped.</param>
/// <param name="Message">Short English diagnostic message.</param>
public sealed record LiveControlResult(
    bool Accepted,
    int StatusCode,
    string? ErrorCode,
    bool PickupEnabled,
    bool Stopped,
    string Message);

/// <summary>
/// One alert about a character, as shown in the live view and sent to the player's browsers.
/// </summary>
/// <param name="Sequence">The number of the alert within the session of the character; a reader asks for the alerts after the last one it knows.</param>
/// <param name="TimestampUtc">The time of the alert.</param>
/// <param name="Type">The name of the <see cref="LiveAlertEventType"/>.</param>
/// <param name="TitleEn">The English title.</param>
/// <param name="TitleVi">The Vietnamese title.</param>
/// <param name="BodyEn">The English text.</param>
/// <param name="BodyVi">The Vietnamese text.</param>
public sealed record LiveAlertEntry(
    long Sequence,
    DateTimeOffset TimestampUtc,
    string Type,
    string TitleEn,
    string TitleVi,
    string BodyEn,
    string BodyVi);

/// <summary>
/// What happened to a character after the sequence numbers a reader already knows.
/// </summary>
/// <param name="SessionId">The identifier of the recorded session. When it changes, the sequence numbers start again.</param>
/// <param name="Loot">The new loot, oldest first.</param>
/// <param name="LootSequence">The sequence number of the newest loot.</param>
/// <param name="Alerts">The new alerts, oldest first.</param>
/// <param name="AlertSequence">The sequence number of the newest alert.</param>
public sealed record LiveCharacterNews(
    string SessionId,
    IReadOnlyList<LiveLootEntry> Loot,
    long LootSequence,
    IReadOnlyList<LiveAlertEntry> Alerts,
    long AlertSequence);

/// <summary>
/// The kind of a frame of the read-only 3D view.
/// </summary>
public enum LiveSpectatorFrameKind : byte
{
    /// <summary>A game packet from the server to a client.</summary>
    Packet = 0,

    /// <summary>A JSON message (UTF-8) about the view itself: hello, map or end.</summary>
    Message = 1,
}

/// <summary>
/// A frame of the read-only 3D view.
/// </summary>
/// <param name="Kind">The kind of the frame.</param>
/// <param name="Data">The content.</param>
public readonly record struct LiveSpectatorFrame(LiveSpectatorFrameKind Kind, ReadOnlyMemory<byte> Data);

/// <summary>
/// A running read-only 3D view of a character. Disposing it ends the view.
/// </summary>
public interface ILiveSpectatorStream : IAsyncDisposable
{
    /// <summary>
    /// Reads the frames until the view ends.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The frames.</returns>
    IAsyncEnumerable<LiveSpectatorFrame> ReadAllAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The result of the request to watch a character.
/// </summary>
/// <param name="Stream">The view, or <see langword="null"/> when it was refused.</param>
/// <param name="ErrorCode">The error code of <see cref="LiveErrorCodes"/>, or <see langword="null"/>.</param>
public sealed record LiveSpectatorOpenResult(ILiveSpectatorStream? Stream, string? ErrorCode);
