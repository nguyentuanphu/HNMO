// <copyright file="ArcaBattleEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;

/// <summary>
/// End-to-end Arca Battle coordinator uniting <see cref="ArcaBattleRoster"/> (6×30 cap),
/// <see cref="ArcaBattleScoreboard"/> (kills, obelisk captures, hold ticks), and battle lifecycle.
/// </summary>
public sealed class ArcaBattleEngine
{
    /// <summary>Points awarded for capturing an obelisk.</summary>
    public const int ObeliskCapturePoints = 50;

    /// <summary>Points awarded per tick for each held obelisk.</summary>
    public const int ObeliskHoldTickPoints = 10;

    /// <summary>Points awarded for defeating an enemy player during the battle.</summary>
    public const int KillPoints = 5;

    private readonly Lock _gate = new();
    private readonly ArcaBattleRoster _roster = new();
    private readonly ArcaBattleScoreboard _scoreboard = new();
    private readonly Dictionary<int, string> _obeliskIds = [];
    private readonly HashSet<string> _enteredGuilds = new(StringComparer.OrdinalIgnoreCase);
    private DateTime? _startedAtUtc;
    private TimeSpan _duration = TimeSpan.FromMinutes(30);
    private ArcaBattleResult? _lastResult;

    /// <summary>Gets the current event phase.</summary>
    public ArcaBattlePhase Phase => this._roster.Phase;

    /// <summary>Gets the roster.</summary>
    public ArcaBattleRoster Roster => this._roster;

    /// <summary>Gets the scoreboard.</summary>
    public ArcaBattleScoreboard Scoreboard => this._scoreboard;

    /// <summary>Gets the result of the most recently ended battle, if any.</summary>
    public ArcaBattleResult? LastResult
    {
        get
        {
            lock (this._gate)
            {
                return this._lastResult;
            }
        }
    }

    /// <summary>Opens registration and clears prior state.</summary>
    /// <param name="duration">Battle duration once started.</param>
    public void OpenRegistration(TimeSpan? duration = null)
    {
        lock (this._gate)
        {
            this._roster.OpenRegistration();
            this._scoreboard.Reset();
            this._obeliskIds.Clear();
            this._enteredGuilds.Clear();
            this._startedAtUtc = null;
            this._lastResult = null;
            if (duration is { } d && d > TimeSpan.Zero)
            {
                this._duration = d;
            }
        }
    }

    /// <summary>Registers a guild member while registration is open.</summary>
    /// <param name="guildName">The guild name.</param>
    /// <param name="characterName">The character name.</param>
    /// <returns><c>true</c> if registered.</returns>
    public bool TryRegister(string guildName, string characterName)
    {
        lock (this._gate)
        {
            if (!this._roster.TryRegister(guildName, characterName))
            {
                return false;
            }

            this._enteredGuilds.Add(guildName);
            return true;
        }
    }

    /// <summary>Starts the battle if at least one guild registered.</summary>
    /// <param name="nowUtc">Start timestamp in UTC.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStartBattle(DateTime nowUtc)
    {
        lock (this._gate)
        {
            if (!this._roster.TryStartBattle())
            {
                return false;
            }

            this._startedAtUtc = nowUtc;
            return true;
        }
    }

    /// <summary>Records an obelisk capture during an active battle and awards capture points.</summary>
    /// <param name="obeliskId">The obelisk ID.</param>
    /// <param name="guildName">The capturing guild.</param>
    /// <returns><c>true</c> if ownership changed and points were awarded.</returns>
    public bool TryCaptureObelisk(int obeliskId, string guildName)
    {
        lock (this._gate)
        {
            if (this._roster.Phase != ArcaBattlePhase.Battle || !this._enteredGuilds.Contains(guildName))
            {
                return false;
            }

            if (!this._scoreboard.CaptureObelisk(obeliskId, guildName))
            {
                return false;
            }

            this._obeliskIds[obeliskId] = guildName;
            this._scoreboard.AddPoints(guildName, ObeliskCapturePoints);
            return true;
        }
    }

    /// <summary>Records a player kill during an active battle and awards kill points.</summary>
    /// <param name="killerGuild">The killer's guild.</param>
    /// <param name="victimGuild">The victim's guild.</param>
    /// <returns><c>true</c> if points were awarded.</returns>
    public bool RecordKill(string killerGuild, string victimGuild)
    {
        lock (this._gate)
        {
            if (this._roster.Phase != ArcaBattlePhase.Battle
                || !this._enteredGuilds.Contains(killerGuild)
                || !this._enteredGuilds.Contains(victimGuild)
                || string.Equals(killerGuild, victimGuild, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            this._scoreboard.AddPoints(killerGuild, KillPoints);
            return true;
        }
    }

    /// <summary>Advances one battle tick: awards hold points for owned obelisks and ends the battle when time expires.</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>The final <see cref="ArcaBattleResult"/> if the battle ended on this tick; otherwise <c>null</c>.</returns>
    public ArcaBattleResult? Tick(DateTime nowUtc)
    {
        lock (this._gate)
        {
            if (this._roster.Phase != ArcaBattlePhase.Battle)
            {
                return null;
            }

            foreach (var owner in this._obeliskIds.Values)
            {
                this._scoreboard.AddPoints(owner, ObeliskHoldTickPoints);
            }

            if (this._startedAtUtc is { } started && nowUtc - started >= this._duration)
            {
                return this.EndBattleLocked();
            }

            return null;
        }
    }

    /// <summary>Ends the active battle immediately and captures the winner snapshot.</summary>
    /// <returns>The final result, or <c>null</c> if not in battle.</returns>
    public ArcaBattleResult? TryEndBattle()
    {
        lock (this._gate)
        {
            return this._roster.Phase == ArcaBattlePhase.Battle ? this.EndBattleLocked() : null;
        }
    }

    /// <summary>Resets the engine back to <see cref="ArcaBattlePhase.Idle"/>.</summary>
    public void Reset()
    {
        lock (this._gate)
        {
            this._roster.Reset();
            this._scoreboard.Reset();
            this._obeliskIds.Clear();
            this._enteredGuilds.Clear();
            this._startedAtUtc = null;
            this._lastResult = null;
        }
    }

    private ArcaBattleResult EndBattleLocked()
    {
        this._roster.TryEndBattle();
        var winner = this._scoreboard.GetWinner();
        var standings = this._enteredGuilds
            .Select(g => new KeyValuePair<string, int>(g, this._scoreboard.GetScore(g)))
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var result = new ArcaBattleResult(
            winner,
            winner is null ? 0 : this._scoreboard.GetScore(winner),
            this._roster.GuildCount,
            this._roster.TotalMemberCount,
            standings);
        this._lastResult = result;
        return result;
    }
}
