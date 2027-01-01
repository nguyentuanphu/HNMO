// <copyright file="LiveEventStreamService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveEventStream;

using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;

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

/// <summary>Read-only snapshot of a running Blood Castle or Devil Square instance (no chat, no hidden GM names).</summary>
public sealed record LiveEventSnapshot(
    [property: JsonPropertyName("eventType")] string EventType,
    [property: JsonPropertyName("gameLevel")] int GameLevel,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("mapNumber")] short MapNumber,
    [property: JsonPropertyName("mapName")] string MapName,
    [property: JsonPropertyName("participants")] IReadOnlyList<LiveEventParticipant> Participants,
    [property: JsonPropertyName("monsters")] IReadOnlyList<LiveEventMonster> Monsters,
    [property: JsonPropertyName("remainingSeconds")] int? RemainingSeconds = null);

/// <summary>Envelope returned by <c>GET /api/events/live</c>.</summary>
public sealed record LiveEventStreamResponse(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("activeViewers")] int ActiveViewers,
    [property: JsonPropertyName("maxViewers")] int MaxViewers,
    [property: JsonPropertyName("events")] IReadOnlyList<LiveEventSnapshot> Events);

/// <summary>
/// Builds read-only event map snapshots for Blood Castle and Devil Square (Row 81)
/// and enforces the concurrent viewer limit.
/// </summary>
public sealed class LiveEventStreamService
{
    private const int MaxMonstersPerSnapshot = 200;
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

    /// <summary>Builds read-only snapshots of active Blood Castle and Devil Square instances.</summary>
    public async ValueTask<IReadOnlyList<LiveEventSnapshot>> BuildSnapshotsAsync(
        IGameContext gameContext,
        LiveEventStreamConfiguration config,
        string? eventTypeFilter = null,
        int? gameLevelFilter = null)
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
            if (definition.Type is not (MiniGameType.BloodCastle or MiniGameType.DevilSquare))
            {
                continue;
            }

            if (definition.Type == MiniGameType.BloodCastle && !config.AllowBloodCastle)
            {
                continue;
            }

            if (definition.Type == MiniGameType.DevilSquare && !config.AllowDevilSquare)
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

            result.Add(await BuildSingleSnapshotAsync(running).ConfigureAwait(false));
        }

        return result;
    }

    /// <summary>Builds a read-only snapshot of a single event instance, strictly omitting hidden GMs and chat.</summary>
    public static ValueTask<LiveEventSnapshot> BuildSingleSnapshotAsync(MiniGameContext miniGame)
    {
        ArgumentNullException.ThrowIfNull(miniGame);

        var participants = new List<LiveEventParticipant>();
        var monsters = new List<LiveEventMonster>();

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
            else if (obj is NPC.Monster { IsAlive: true } monster && monsters.Count < MaxMonstersPerSnapshot)
            {
                monsters.Add(new LiveEventMonster(monster.Definition.Number, monster.Position.X, monster.Position.Y));
            }
        }

        var remaining = miniGame.CurrentRemainingTime;
        int? remainingSeconds = remaining > TimeSpan.Zero ? (int)Math.Ceiling(remaining.TotalSeconds) : null;

        var snapshot = new LiveEventSnapshot(
            miniGame.Definition.Type.ToString(),
            miniGame.Definition.GameLevel,
            miniGame.State.ToString(),
            miniGame.Map.Definition.Number,
            miniGame.Map.Definition.Name.Value ?? string.Empty,
            participants,
            monsters,
            remainingSeconds);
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
