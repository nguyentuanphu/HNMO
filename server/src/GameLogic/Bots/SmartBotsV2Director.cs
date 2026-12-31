// <copyright file="SmartBotsV2Director.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.GameLogic.Inspect;
using HNMO.Integrity;

/// <summary>
/// Host policy for Smarter Bots v2 (<c>SBOT-AE-01</c>).
/// </summary>
public sealed record SmartBotsV2Policy(
    bool Enabled = false,
    bool IsClassicSeason = false,
    int MinBots = 2,
    int MaxBots = 20,
    int MaxRealPlayersForZeroScale = 40,
    int YieldRadiusTiles = 8,
    int YieldGraceSeconds = 10,
    int TownRestSeconds = 30,
    int HuntCycleMinutes = 20,
    bool AllowEventParticipation = true)
{
    /// <summary>Default-safe policy with Smarter Bots v2 disabled.</summary>
    public static SmartBotsV2Policy CreateDefaultSafe(bool isClassicSeason = false) => new(
        Enabled: false,
        IsClassicSeason: isClassicSeason);

    /// <summary>Normalizes policy bounds safely.</summary>
    public SmartBotsV2Policy Normalize()
    {
        var min = Math.Clamp(this.MinBots, 0, 500);
        var max = Math.Clamp(this.MaxBots, min, 500);
        return this with
        {
            MinBots = min,
            MaxBots = max,
            MaxRealPlayersForZeroScale = Math.Max(1, this.MaxRealPlayersForZeroScale),
            YieldRadiusTiles = Math.Clamp(this.YieldRadiusTiles, 1, 32),
            YieldGraceSeconds = Math.Clamp(this.YieldGraceSeconds, 0, 120),
            TownRestSeconds = Math.Clamp(this.TownRestSeconds, 5, 600),
            HuntCycleMinutes = Math.Clamp(this.HuntCycleMinutes, 1, 240),
        };
    }
}

/// <summary>
/// Bot lifecycle phase for the natural Town-to-Hunt &amp; Event cycle.
/// </summary>
public enum BotActivityPhase
{
    /// <summary>Resting/vending in town safezone.</summary>
    TownRest = 0,

    /// <summary>Moving from town to hunting spot.</summary>
    TransitToHunt = 1,

    /// <summary>Actively hunting on spot.</summary>
    Hunting = 2,

    /// <summary>Participating in a scheduled event (BC/DS/CC).</summary>
    EventParticipation = 3,
}

/// <summary>
/// Yield-to-Player evaluation outcome.
/// </summary>
public enum BotYieldOutcome
{
    /// <summary>No real player nearby; keep hunting.</summary>
    HoldSpot = 0,

    /// <summary>Real player detected within radius; grace timer running.</summary>
    GraceCountdown = 1,

    /// <summary>Grace timer elapsed with real player still nearby; relocate to unoccupied spot.</summary>
    Relocate = 2,
}

/// <summary>
/// Presence of a player (real or bot) on a map.
/// </summary>
public readonly record struct MapPresence(
    string Name,
    bool IsBot,
    int MapId,
    byte X,
    byte Y);

/// <summary>
/// Candidate hunting spot.
/// </summary>
public readonly record struct SpotCoordinate(
    int MapId,
    byte X,
    byte Y);

/// <summary>
/// Mutable state for a Smarter Bots v2 bot.
/// </summary>
public sealed class SmartBotRuntimeState
{
    /// <summary>Gets or sets the bot identifier.</summary>
    public string BotId { get; set; } = string.Empty;

    /// <summary>Gets or sets the current map ID.</summary>
    public int MapId { get; set; }

    /// <summary>Gets or sets current X coordinate.</summary>
    public byte X { get; set; }

    /// <summary>Gets or sets current Y coordinate.</summary>
    public byte Y { get; set; }

    /// <summary>Gets or sets the current activity phase.</summary>
    public BotActivityPhase Phase { get; set; } = BotActivityPhase.TownRest;

    /// <summary>Gets or sets when the current phase started.</summary>
    public DateTimeOffset PhaseStartedUtc { get; set; }

    /// <summary>Gets or sets when a nearby real player was first detected for yield grace.</summary>
    public DateTimeOffset? YieldDetectedAtUtc { get; set; }
}

/// <summary>
/// Result of evaluating Yield-to-Player for one bot.
/// </summary>
public sealed record BotYieldDecision(
    BotYieldOutcome Outcome,
    SpotCoordinate? RelocateTarget);

/// <summary>
/// Result of reconciling dynamic bot population.
/// </summary>
public readonly record struct BotPopulationPlan(
    int TargetBotCount,
    int SpawnDelta,
    int DespawnDelta);

/// <summary>
/// Coordinates Smarter Bots v2 (<c>SBOT-AE-01</c>):
/// Yield-to-Player, Dynamic Bot Population (<c>[minBots, maxBots]</c>), and Natural Town-to-Hunt &amp; Event cycle,
/// strictly gated by Hub switch <c>smart_bots_v2</c> (default OFF) and Classic <c>0.97d</c> bounds.
/// </summary>
public sealed class SmartBotsV2Director
{
    /// <summary>Hub feature policy switch key (DEFAULT OFF, fail-closed).</summary>
    public const string FeatureSwitchKey = "smart_bots_v2";

    private static readonly HashSet<int> ClassicAllowedMapIds = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17];
    private static readonly HashSet<byte> ClassicAllowedClassNumbers = [0, 1, 16, 17, 32, 33, 48];
    private static readonly HashSet<string> ClassicAllowedEvents = new(StringComparer.OrdinalIgnoreCase) { "BC", "DS" };

    private readonly Func<EffectiveFeaturePolicyState> _policyProvider;
    private readonly Func<DateTimeOffset> _utcNow;

    /// <summary>Initializes a new instance of the <see cref="SmartBotsV2Director"/> class.</summary>
    public SmartBotsV2Director(
        Func<EffectiveFeaturePolicyState>? policyProvider = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._policyProvider = policyProvider ?? (() => DeveloperHub.EvaluateFeaturePolicy());
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Evaluates whether the <c>smart_bots_v2</c> Hub switch is enabled (fail-closed).</summary>
    public static bool IsHubSwitchEnabled(EffectiveFeaturePolicyState policy)
        => PlayerInspectService.IsHubSwitchEnabled(FeatureSwitchKey, policy);

    /// <summary>Returns <c>true</c> if the Hub switch is enabled right now.</summary>
    public bool IsEntitled() => IsHubSwitchEnabled(this._policyProvider());

    /// <summary>Returns <c>true</c> if <paramref name="mapId"/> and <paramref name="classNumber"/> respect Classic <c>0.97d</c> bounds.</summary>
    public static bool IsWithinBounds(SmartBotsV2Policy policy, int mapId, byte classNumber)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (!policy.IsClassicSeason)
        {
            return mapId >= 0;
        }

        return ClassicAllowedMapIds.Contains(mapId) && ClassicAllowedClassNumbers.Contains(classNumber);
    }

    /// <summary>
    /// Computes the target bot count within <c>[MinBots, MaxBots]</c>, scaling down as <paramref name="realPlayerCount"/> climbs.
    /// </summary>
    public int ComputeTargetBotCount(int realPlayerCount, SmartBotsV2Policy hostPolicy)
    {
        ArgumentNullException.ThrowIfNull(hostPolicy);
        var normalized = hostPolicy.Normalize();
        if (!this.IsEntitled() || !normalized.Enabled)
        {
            return 0;
        }

        var clampedReal = Math.Max(0, realPlayerCount);
        var ratio = Math.Clamp(1.0 - ((double)clampedReal / normalized.MaxRealPlayersForZeroScale), 0.0, 1.0);
        var scaled = normalized.MinBots + (int)Math.Round((normalized.MaxBots - normalized.MinBots) * ratio, MidpointRounding.AwayFromZero);
        return Math.Clamp(scaled, normalized.MinBots, normalized.MaxBots);
    }

    /// <summary>
    /// Computes spawn/despawn deltas to reach the dynamic target bot count.
    /// </summary>
    public BotPopulationPlan ReconcilePopulation(int currentBotCount, int realPlayerCount, SmartBotsV2Policy hostPolicy)
    {
        var target = this.ComputeTargetBotCount(realPlayerCount, hostPolicy);
        var current = Math.Max(0, currentBotCount);
        return target >= current
            ? new BotPopulationPlan(target, SpawnDelta: target - current, DespawnDelta: 0)
            : new BotPopulationPlan(target, SpawnDelta: 0, DespawnDelta: current - target);
    }

    /// <summary>
    /// Evaluates Yield-to-Player: detects a real non-bot player within <see cref="SmartBotsV2Policy.YieldRadiusTiles"/>,
    /// waits out the grace period, and selects an unoccupied candidate spot to relocate.
    /// </summary>
    public BotYieldDecision EvaluateYieldToPlayer(
        SmartBotRuntimeState bot,
        IReadOnlyList<MapPresence> presences,
        IReadOnlyList<SpotCoordinate> candidateSpots,
        SmartBotsV2Policy hostPolicy)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(presences);
        ArgumentNullException.ThrowIfNull(candidateSpots);
        ArgumentNullException.ThrowIfNull(hostPolicy);

        var normalized = hostPolicy.Normalize();
        if (!this.IsEntitled() || !normalized.Enabled)
        {
            bot.YieldDetectedAtUtc = null;
            return new BotYieldDecision(BotYieldOutcome.HoldSpot, null);
        }

        var now = this._utcNow();
        var radiusSq = normalized.YieldRadiusTiles * normalized.YieldRadiusTiles;

        var realPlayerNearby = presences.Any(p =>
            !p.IsBot
            && p.MapId == bot.MapId
            && DistanceSq(p.X, p.Y, bot.X, bot.Y) <= radiusSq);

        if (!realPlayerNearby)
        {
            bot.YieldDetectedAtUtc = null;
            return new BotYieldDecision(BotYieldOutcome.HoldSpot, null);
        }

        bot.YieldDetectedAtUtc ??= now;
        var elapsed = now - bot.YieldDetectedAtUtc.Value;
        if (elapsed < TimeSpan.FromSeconds(normalized.YieldGraceSeconds))
        {
            return new BotYieldDecision(BotYieldOutcome.GraceCountdown, null);
        }

        // Find an unoccupied candidate spot (no real player within YieldRadiusTiles).
        var unoccupied = candidateSpots
            .Where(s => !normalized.IsClassicSeason || ClassicAllowedMapIds.Contains(s.MapId))
            .Where(s => !(s.MapId == bot.MapId && s.X == bot.X && s.Y == bot.Y))
            .FirstOrDefault(s => !presences.Any(p =>
                !p.IsBot
                && p.MapId == s.MapId
                && DistanceSq(p.X, p.Y, s.X, s.Y) <= radiusSq));

        if (unoccupied == default && candidateSpots.Count == 0)
        {
            return new BotYieldDecision(BotYieldOutcome.GraceCountdown, null);
        }

        var target = unoccupied != default ? unoccupied : candidateSpots[0];
        bot.MapId = target.MapId;
        bot.X = target.X;
        bot.Y = target.Y;
        bot.YieldDetectedAtUtc = null;
        return new BotYieldDecision(BotYieldOutcome.Relocate, target);
    }

    /// <summary>
    /// Advances a bot's natural Town-to-Hunt &amp; Event cycle.
    /// </summary>
    public BotActivityPhase AdvanceNaturalCycle(
        SmartBotRuntimeState bot,
        SmartBotsV2Policy hostPolicy,
        string? activeEventCode = null)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(hostPolicy);

        var normalized = hostPolicy.Normalize();
        if (!this.IsEntitled() || !normalized.Enabled)
        {
            bot.Phase = BotActivityPhase.TownRest;
            return bot.Phase;
        }

        var now = this._utcNow();
        var elapsed = now - bot.PhaseStartedUtc;

        var canJoinEvent = normalized.AllowEventParticipation
            && !string.IsNullOrWhiteSpace(activeEventCode)
            && (!normalized.IsClassicSeason || ClassicAllowedEvents.Contains(activeEventCode.Trim()));

        switch (bot.Phase)
        {
            case BotActivityPhase.TownRest:
                if (canJoinEvent)
                {
                    bot.Phase = BotActivityPhase.EventParticipation;
                    bot.PhaseStartedUtc = now;
                }
                else if (elapsed >= TimeSpan.FromSeconds(normalized.TownRestSeconds))
                {
                    bot.Phase = BotActivityPhase.TransitToHunt;
                    bot.PhaseStartedUtc = now;
                }

                break;

            case BotActivityPhase.TransitToHunt:
                if (elapsed >= TimeSpan.FromSeconds(5))
                {
                    bot.Phase = BotActivityPhase.Hunting;
                    bot.PhaseStartedUtc = now;
                }

                break;

            case BotActivityPhase.Hunting:
                if (canJoinEvent)
                {
                    bot.Phase = BotActivityPhase.EventParticipation;
                    bot.PhaseStartedUtc = now;
                }
                else if (elapsed >= TimeSpan.FromMinutes(normalized.HuntCycleMinutes))
                {
                    bot.Phase = BotActivityPhase.TownRest;
                    bot.PhaseStartedUtc = now;
                }

                break;

            case BotActivityPhase.EventParticipation:
                if (!canJoinEvent)
                {
                    bot.Phase = BotActivityPhase.TownRest;
                    bot.PhaseStartedUtc = now;
                }

                break;
        }

        return bot.Phase;
    }

    private static int DistanceSq(byte ax, byte ay, byte bx, byte by)
    {
        var dx = ax - bx;
        var dy = ay - by;
        return (dx * dx) + (dy * dy);
    }
}
