// <copyright file="ArenaPendingMatchResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Serializable finished Arena match result persisted for retry after a failed ranking store write.</summary>
public sealed class ArenaPendingMatchResult
{
    /// <summary>Gets or sets the unique match identifier.</summary>
    public string MatchId { get; set; } = string.Empty;

    /// <summary>Gets or sets the battle mode.</summary>
    public ArenaMode Mode { get; set; }

    /// <summary>Gets or sets the UTC completion time used for ledger timestamps.</summary>
    public DateTime CompletedUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether the match completed in a draw.</summary>
    public bool IsDraw { get; set; }

    /// <summary>Gets or sets the winning team for team, duel, or guild modes.</summary>
    public ArenaTeam WinningTeam { get; set; }

    /// <summary>Gets or sets the winning player login for Battle Royale.</summary>
    public string? WinnerLogin { get; set; }

    /// <summary>Gets or sets the guild identifier for Team A in Guild War.</summary>
    public uint TeamAGuildId { get; set; }

    /// <summary>Gets or sets the guild identifier for Team B in Guild War.</summary>
    public uint TeamBGuildId { get; set; }

    /// <summary>Gets or sets the participant snapshots recorded when the match ended.</summary>
    public List<ArenaPendingParticipantResult> Participants { get; set; } = [];

    /// <summary>Creates a serializable snapshot from a finished <see cref="ArenaMatch"/>.</summary>
    /// <param name="match">The finished match.</param>
    /// <param name="completedUtc">UTC completion timestamp.</param>
    /// <returns>The serializable snapshot.</returns>
    public static ArenaPendingMatchResult FromMatch(ArenaMatch match, DateTime completedUtc)
    {
        ArgumentNullException.ThrowIfNull(match);
        return new ArenaPendingMatchResult
        {
            MatchId = match.MatchId,
            Mode = match.Mode,
            CompletedUtc = completedUtc.ToUniversalTime(),
            IsDraw = match.IsDraw,
            WinningTeam = match.WinningTeam,
            WinnerLogin = match.WinnerLogin,
            TeamAGuildId = match.TeamAGuildId,
            TeamBGuildId = match.TeamBGuildId,
            Participants =
            [
                .. match.Participants.Select(p => new ArenaPendingParticipantResult
                {
                    LoginName = p.LoginName,
                    CharacterName = p.CharacterName,
                    GuildId = p.GuildId,
                    Team = p.Team,
                    Kills = p.Kills,
                    Deaths = p.Deaths,
                    Forfeited = p.Forfeited,
                }),
            ],
        };
    }

    /// <summary>Determines whether <paramref name="participant"/> won this finished match.</summary>
    /// <param name="participant">The participant snapshot.</param>
    /// <returns><c>true</c> if winner; otherwise <c>false</c>.</returns>
    public bool IsWinner(ArenaPendingParticipantResult participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        return this.Mode == ArenaMode.BattleRoyale
            ? string.Equals(participant.LoginName, this.WinnerLogin, StringComparison.OrdinalIgnoreCase)
            : participant.Team == this.WinningTeam;
    }
}
