// <copyright file="LiveEventStreamService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveEventStream;

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.Interfaces;

/// <summary>Single visible participant dot on a read-only event map snapshot (no chat, no account login).</summary>
public sealed record LiveEventParticipant(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("x")] byte X,
    [property: JsonPropertyName("y")] byte Y,
    [property: JsonPropertyName("alive")] bool Alive);

/// <summary>Single alive monster dot on a read-only event map snapshot.</summary>
public sealed record LiveEventMonster(
    [property: JsonPropertyName("number")] short Number,
    [property: JsonPropertyName("x")] byte X,
    [property: JsonPropertyName("y")] byte Y);

/// <summary>Single objective target (gate or statue) state on a read-only event map snapshot.</summary>
public sealed record LiveEventTarget(
    [property: JsonPropertyName("number")] short Number,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("x")] byte X,
    [property: JsonPropertyName("y")] byte Y,
    [property: JsonPropertyName("hp")] int Hp,
    [property: JsonPropertyName("maxHp")] int MaxHp,
    [property: JsonPropertyName("alive")] bool Alive);

/// <summary>Read-only snapshot of a running mini-game event instance (no chat, no hidden GM names).</summary>
public sealed record LiveEventSnapshot(
    [property: JsonPropertyName("eventType")] string EventType,
    [property: JsonPropertyName("gameLevel")] int GameLevel,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("mapNumber")] short MapNumber,
    [property: JsonPropertyName("mapName")] string MapName,
    [property: JsonPropertyName("participants")] IReadOnlyList<LiveEventParticipant> Participants,
    [property: JsonPropertyName("monsters")] IReadOnlyList<LiveEventMonster> Monsters,
    [property: JsonPropertyName("remainingSeconds")] int? RemainingSeconds = null,
    [property: JsonPropertyName("targets")] IReadOnlyList<LiveEventTarget>? Targets = null,
    [property: JsonPropertyName("serverId")] int ServerId = 0);

/// <summary>Envelope returned by <c>GET /api/events/live</c>.</summary>
public sealed record LiveEventStreamResponse(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("activeViewers")] int ActiveViewers,
    [property: JsonPropertyName("maxViewers")] int MaxViewers,
    [property: JsonPropertyName("events")] IReadOnlyList<LiveEventSnapshot> Events);

/// <summary>
/// Builds read-only event map snapshots for running mini-game events (Rows 80 &amp; 81)
/// and enforces the concurrent viewer limit.
/// </summary>
public sealed class LiveEventStreamService
{
    private const int MaxMonstersPerSnapshot = 200;
    private const int MaxTargetsPerSnapshot = 50;
    private const short BloodCastleGateNumber = 131;
    private const short BloodCastleStatueNumber = 132;
    private const short IllusionTempleStatueNumber = 380;
    private static readonly TimeSpan DefaultViewerLease = TimeSpan.FromSeconds(30);

    private readonly object _viewerLock = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _viewers = new(StringComparer.Ordinal);

    /// <summary>Attempts to register or refresh a signed-in viewer slot, enforcing <paramref name="maxViewers"/>.</summary>
    public bool TryAcquireViewerSlot(string viewerId, int maxViewers, DateTimeOffset utcNow, TimeSpan? lease = null)
    {
        if (string.IsNullOrWhiteSpace(viewerId))
        {
            return false;
        }

        var cap = Math.Clamp(maxViewers, 1, 500);
        var expiresAt = utcNow + (lease ?? DefaultViewerLease);

        lock (this._viewerLock)
        {
            this.PruneExpired(utcNow);
            if (this._viewers.ContainsKey(viewerId))
            {
                this._viewers[viewerId] = expiresAt;
                return true;
            }

            if (this._viewers.Count >= cap)
            {
                return false;
            }

            this._viewers[viewerId] = expiresAt;
            return true;
        }
    }

    /// <summary>Releases a viewer slot immediately.</summary>
    public void ReleaseViewerSlot(string viewerId)
    {
        if (!string.IsNullOrWhiteSpace(viewerId))
        {
            this._viewers.TryRemove(viewerId, out _);
        }
    }

    /// <summary>Returns the current number of active non-expired viewers.</summary>
    public int GetActiveViewerCount(DateTimeOffset utcNow)
    {
        lock (this._viewerLock)
        {
            this.PruneExpired(utcNow);
            return this._viewers.Count;
        }
    }

    /// <summary>Returns whether the given mini-game type is enabled in <paramref name="config"/>.</summary>
    public static bool IsEventTypeAllowed(MiniGameType type, LiveEventStreamConfiguration config)
        => type switch
        {
            MiniGameType.BloodCastle => config.AllowBloodCastle,
            MiniGameType.DevilSquare => config.AllowDevilSquare,
            MiniGameType.ChaosCastle => config.AllowChaosCastle,
            MiniGameType.IllusionTemple => config.AllowIllusionTemple,
            MiniGameType.Doppelganger => config.AllowDoppelganger,
            MiniGameType.Kanturu => config.AllowKanturu,
            MiniGameType.ImperialGuardian => config.AllowImperialGuardian,
            _ => false,
        };

    /// <summary>Classifies an objective NPC/destructible number into a stable live-view kind string.</summary>
    public static string ClassifyTargetKind(short number)
        => number switch
        {
            BloodCastleStatueNumber or IllusionTempleStatueNumber => "statue",
            BloodCastleGateNumber => "gate",
            _ => "gate",
        };

    /// <summary>Builds read-only snapshots of active mini-game event instances.</summary>
    public async ValueTask<IReadOnlyList<LiveEventSnapshot>> BuildSnapshotsAsync(
        IGameContext gameContext,
        LiveEventStreamConfiguration config,
        string? eventTypeFilter = null,
        int? gameLevelFilter = null,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(config);

        if (!config.Enabled)
        {
            return [];
        }

        var result = new List<LiveEventSnapshot>();
        foreach (var definition in gameContext.Configuration.MiniGameDefinitions)
        {
            if (!IsEventTypeAllowed(definition.Type, config))
            {
                continue;
            }

            var typeName = definition.Type.ToString();
            if (!string.IsNullOrWhiteSpace(eventTypeFilter)
                && !string.Equals(typeName, eventTypeFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (gameLevelFilter is { } lvl && definition.GameLevel != lvl)
            {
                continue;
            }

            if (gameContext.MiniGames.TryGetRunningMiniGame(definition, null) is not { } running)
            {
                continue;
            }

            result.Add(await BuildSingleSnapshotAsync(running, culture).ConfigureAwait(false));
        }

        return result;
    }

    /// <summary>Returns the map display name in the reader's language without raw localization markers.</summary>
    public static string FormatMapName(LocalizedString name, CultureInfo? culture = null)
        => (culture is null
            ? name.ValueInNeutralLanguage
            : name.GetTranslation(culture)) ?? string.Empty;

    /// <summary>Builds a read-only snapshot of a single event instance, strictly omitting hidden GMs and chat.</summary>
    public static ValueTask<LiveEventSnapshot> BuildSingleSnapshotAsync(MiniGameContext miniGame, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(miniGame);

        var participants = new List<LiveEventParticipant>();
        var monsters = new List<LiveEventMonster>();
        var targets = new List<LiveEventTarget>();

        foreach (var obj in miniGame.Map.GetAttackablesInRange(new HNMO.Pathfinding.Point(128, 128), 255))
        {
            if (obj is Player player)
            {
                if (IsHiddenFromSpectators(player))
                {
                    continue;
                }

                var name = player.SelectedCharacter?.Name ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                participants.Add(new LiveEventParticipant(name, player.Position.X, player.Position.Y, player.IsAlive));
            }
            else if (obj is NPC.Destructible destructible && targets.Count < MaxTargetsPerSnapshot)
            {
                var maxHp = (int)Math.Max(0, destructible.Attributes[Attributes.Stats.MaximumHealth]);
                var hp = Math.Max(0, destructible.Health);
                targets.Add(new LiveEventTarget(
                    destructible.Definition.Number,
                    ClassifyTargetKind(destructible.Definition.Number),
                    destructible.Position.X,
                    destructible.Position.Y,
                    hp,
                    maxHp,
                    destructible.IsAlive));
            }
            else if (obj is NPC.Monster monster)
            {
                if (monster.Definition.Number == IllusionTempleStatueNumber && targets.Count < MaxTargetsPerSnapshot)
                {
                    var maxHp = (int)Math.Max(0, monster.Attributes[Attributes.Stats.MaximumHealth]);
                    var hp = Math.Max(0, monster.Health);
                    targets.Add(new LiveEventTarget(
                        monster.Definition.Number,
                        "statue",
                        monster.Position.X,
                        monster.Position.Y,
                        hp,
                        maxHp,
                        monster.IsAlive));
                }
                else if (monster.IsAlive && monsters.Count < MaxMonstersPerSnapshot)
                {
                    monsters.Add(new LiveEventMonster(monster.Definition.Number, monster.Position.X, monster.Position.Y));
                }
            }
        }

        var remaining = miniGame.CurrentRemainingTime;
        int? remainingSeconds = remaining > TimeSpan.Zero ? (int)Math.Ceiling(remaining.TotalSeconds) : null;

        var snapshot = new LiveEventSnapshot(
            miniGame.Definition.Type.ToString(),
            miniGame.Definition.GameLevel,
            miniGame.State.ToString(),
            miniGame.Map.Definition.Number,
            FormatMapName(miniGame.Map.Definition.Name, culture),
            participants,
            monsters,
            remainingSeconds,
            targets,
            miniGame.GameContext is IGameServerContext gs ? gs.Id : 0);
        return ValueTask.FromResult(snapshot);
    }

    /// <summary>Returns <see langword="true"/> when a player (especially a hidden GM) must not appear in the live event stream.</summary>
    public static bool IsHiddenFromSpectators(Player player)
        => player.IsInvisible
           && (player.SelectedCharacter?.CharacterStatus == CharacterStatus.GameMaster || player.IsInvisible);

    private void PruneExpired(DateTimeOffset utcNow)
    {
        foreach (var (id, expiresAt) in this._viewers)
        {
            if (expiresAt <= utcNow)
            {
                this._viewers.TryRemove(id, out _);
            }
        }
    }
}
