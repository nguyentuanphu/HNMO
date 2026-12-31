// <copyright file="ArenaMatch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Represents a single live or completed Arena battle across 1v1, 5v5, Battle Royale, or Guild War.</summary>
public sealed class ArenaMatch
{
    private readonly List<ArenaParticipant> _participants = [];

    /// <summary>Initializes a new instance of the <see cref="ArenaMatch"/> class.</summary>
    /// <param name="mode">Battle mode.</param>
    /// <param name="participants">Assigned participants.</param>
    /// <param name="startedUtc">UTC start timestamp.</param>
    /// <param name="killTarget">Optional kill target override.</param>
    public ArenaMatch(ArenaMode mode, IEnumerable<ArenaParticipant> participants, DateTime startedUtc, int? killTarget = null)
    {
        if (mode == ArenaMode.None)
        {
            throw new ArgumentOutOfRangeException(nameof(mode), "Arena mode must be specified.");
        }

        this.MatchId = Guid.NewGuid().ToString("N")[..12];
        this.Mode = mode;
        this.StartedUtc = startedUtc.ToUniversalTime();
        this.KillTarget = killTarget ?? DefaultKillTarget(mode);
        this._participants.AddRange(participants);
        this.State = ArenaMatchState.Active;

        this.TeamAGuildId = this._participants.FirstOrDefault(p => p.Team == ArenaTeam.TeamA && p.GuildId > 0)?.GuildId ?? 0;
        this.TeamBGuildId = this._participants.FirstOrDefault(p => p.Team == ArenaTeam.TeamB && p.GuildId > 0)?.GuildId ?? 0;
    }

    /// <summary>Gets the unique match identifier.</summary>
    public string MatchId { get; }

    /// <summary>Gets the battle mode.</summary>
    public ArenaMode Mode { get; }

    /// <summary>Gets the UTC start time.</summary>
    public DateTime StartedUtc { get; }

    /// <summary>Gets the UTC completion time, if finished.</summary>
    public DateTime? FinishedUtc { get; private set; }

    /// <summary>Gets the kills required to win team/duel modes.</summary>
    public int KillTarget { get; }

    /// <summary>Gets the current match lifecycle state.</summary>
    public ArenaMatchState State { get; private set; }

    /// <summary>Gets the winning team for team/duel/guild modes.</summary>
    public ArenaTeam WinningTeam { get; private set; }

    /// <summary>Gets the winning player login for Battle Royale.</summary>
    public string? WinnerLogin { get; private set; }

    /// <summary>Gets the winning player character name for Battle Royale.</summary>
    public string? WinnerCharacterName { get; private set; }

    /// <summary>Gets the score of <see cref="ArenaTeam.TeamA"/>.</summary>
    public int TeamAScore { get; private set; }

    /// <summary>Gets the score of <see cref="ArenaTeam.TeamB"/>.</summary>
    public int TeamBScore { get; private set; }

    /// <summary>Gets the guild identifier for Team A in Guild War.</summary>
    public uint TeamAGuildId { get; }

    /// <summary>Gets the guild identifier for Team B in Guild War.</summary>
    public uint TeamBGuildId { get; }

    /// <summary>Gets a value indicating whether the match completed in a draw.</summary>
    public bool IsDraw => this.State == ArenaMatchState.Finished
        && (this.Mode == ArenaMode.BattleRoyale ? string.IsNullOrWhiteSpace(this.WinnerLogin) : this.WinningTeam == ArenaTeam.None);

    /// <summary>Gets all participants in the match.</summary>
    public IReadOnlyList<ArenaParticipant> Participants => this._participants;

    /// <summary>Determines whether <paramref name="attacker"/> may damage <paramref name="target"/> under the match rules.</summary>
    /// <param name="attacker">The attacking player.</param>
    /// <param name="target">The target player.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    public bool CanAttack(Player attacker, Player target)
    {
        if (this.State != ArenaMatchState.Active || ReferenceEquals(attacker, target))
        {
            return false;
        }

        var a = this.FindParticipant(attacker);
        var t = this.FindParticipant(target);
        if (a is null || t is null || !a.IsActive || !t.IsActive)
        {
            return false;
        }

        if (this.Mode == ArenaMode.BattleRoyale)
        {
            return true;
        }

        if (this.Mode == ArenaMode.GuildWar && a.GuildId > 0 && a.GuildId == t.GuildId)
        {
            return false;
        }

        return a.Team != t.Team;
    }

    /// <summary>Registers a kill between <paramref name="victim"/> and <paramref name="killer"/> and finishes the match if a win condition is met.</summary>
    /// <param name="victim">The defeated player.</param>
    /// <param name="killer">The killing player.</param>
    /// <param name="nowUtc">UTC timestamp.</param>
    /// <returns><c>true</c> if this kill ended the match; otherwise <c>false</c>.</returns>
    public bool RegisterKill(Player victim, Player killer, DateTime nowUtc)
    {
        if (this.State != ArenaMatchState.Active)
        {
            return false;
        }

        var v = this.FindParticipant(victim);
        var k = this.FindParticipant(killer);
        if (v is null || k is null || !this.CanAttack(killer, victim))
        {
            return false;
        }

        v.Deaths++;
        k.Kills++;

        if (this.Mode == ArenaMode.BattleRoyale)
        {
            v.Eliminated = true;
            var remaining = this._participants.Where(p => p.IsActive).ToList();
            if (remaining.Count <= 1)
            {
                this.FinishRoyale(remaining.FirstOrDefault() ?? k, nowUtc);
                return true;
            }

            return false;
        }

        if (k.Team == ArenaTeam.TeamA)
        {
            this.TeamAScore++;
            if (this.TeamAScore >= this.KillTarget)
            {
                this.FinishTeam(ArenaTeam.TeamA, nowUtc);
                return true;
            }
        }
        else if (k.Team == ArenaTeam.TeamB)
        {
            this.TeamBScore++;
            if (this.TeamBScore >= this.KillTarget)
            {
                this.FinishTeam(ArenaTeam.TeamB, nowUtc);
                return true;
            }
        }

        return false;
    }

    /// <summary>Marks <paramref name="player"/> as forfeited/disconnected and finishes the match if a side has no active fighters.</summary>
    /// <param name="player">The departing player.</param>
    /// <param name="nowUtc">UTC timestamp.</param>
    /// <returns><c>true</c> if the match ended as a result; otherwise <c>false</c>.</returns>
    public bool Forfeit(Player player, DateTime nowUtc)
    {
        if (this.State != ArenaMatchState.Active)
        {
            return false;
        }

        var participant = this.FindParticipant(player);
        if (participant is null || participant.Forfeited)
        {
            return false;
        }

        participant.Forfeited = true;

        if (this.Mode == ArenaMode.BattleRoyale)
        {
            var remaining = this._participants.Where(p => p.IsActive).ToList();
            if (remaining.Count == 1)
            {
                this.FinishRoyale(remaining[0], nowUtc);
                return true;
            }

            if (remaining.Count == 0)
            {
                this.State = ArenaMatchState.Cancelled;
                this.FinishedUtc = nowUtc.ToUniversalTime();
                return true;
            }

            return false;
        }

        var activeA = this._participants.Any(p => p.Team == ArenaTeam.TeamA && p.IsActive);
        var activeB = this._participants.Any(p => p.Team == ArenaTeam.TeamB && p.IsActive);
        if (!activeA && activeB)
        {
            this.FinishTeam(ArenaTeam.TeamB, nowUtc);
            return true;
        }

        if (!activeB && activeA)
        {
            this.FinishTeam(ArenaTeam.TeamA, nowUtc);
            return true;
        }

        if (!activeA && !activeB)
        {
            this.State = ArenaMatchState.Cancelled;
            this.FinishedUtc = nowUtc.ToUniversalTime();
            return true;
        }

        return false;
    }

    /// <summary>Finishes the match by time limit using current score or kill leaders.</summary>
    /// <param name="nowUtc">UTC timestamp.</param>
    public void FinishByTime(DateTime nowUtc)
    {
        if (this.State != ArenaMatchState.Active)
        {
            return;
        }

        if (this.Mode == ArenaMode.BattleRoyale)
        {
            var winner = this._participants
                .OrderByDescending(p => p.IsActive)
                .ThenByDescending(p => p.Kills)
                .ThenBy(p => p.Deaths)
                .FirstOrDefault();
            this.FinishRoyale(winner, nowUtc);
            return;
        }

        var winnerTeam = this.TeamAScore > this.TeamBScore
            ? ArenaTeam.TeamA
            : this.TeamBScore > this.TeamAScore
                ? ArenaTeam.TeamB
                : ArenaTeam.None;
        this.FinishTeam(winnerTeam, nowUtc);
    }

    /// <summary>Returns whether <paramref name="participant"/> won the completed match.</summary>
    /// <param name="participant">The participant.</param>
    /// <returns><c>true</c> if winner; otherwise <c>false</c>.</returns>
    public bool IsWinner(ArenaParticipant participant)
    {
        if (this.State != ArenaMatchState.Finished)
        {
            return false;
        }

        return this.Mode == ArenaMode.BattleRoyale
            ? string.Equals(participant.LoginName, this.WinnerLogin, StringComparison.OrdinalIgnoreCase)
            : participant.Team == this.WinningTeam;
    }

    /// <summary>Finds a participant by player reference.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The participant, or <c>null</c>.</returns>
    public ArenaParticipant? FindParticipant(Player player)
        => this._participants.FirstOrDefault(p => ReferenceEquals(p.Player, player));

    private static int DefaultKillTarget(ArenaMode mode) => mode switch
    {
        ArenaMode.Duel1v1 => 3,
        ArenaMode.Team5v5 => 15,
        ArenaMode.GuildWar => 20,
        _ => 1,
    };

    private void FinishTeam(ArenaTeam winner, DateTime nowUtc)
    {
        this.WinningTeam = winner;
        this.State = ArenaMatchState.Finished;
        this.FinishedUtc = nowUtc.ToUniversalTime();
    }

    private void FinishRoyale(ArenaParticipant? winner, DateTime nowUtc)
    {
        this.WinnerLogin = winner?.LoginName;
        this.WinnerCharacterName = winner?.CharacterName;
        this.State = ArenaMatchState.Finished;
        this.FinishedUtc = nowUtc.ToUniversalTime();
    }
}
