// <copyright file="ArenaParticipant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Runtime state of a player participating in an Arena match.</summary>
public sealed class ArenaParticipant
{
    /// <summary>Initializes a new instance of the <see cref="ArenaParticipant"/> class.</summary>
    /// <param name="player">The live player instance.</param>
    /// <param name="team">Assigned side.</param>
    public ArenaParticipant(Player player, ArenaTeam team)
    {
        ArgumentNullException.ThrowIfNull(player);
        this.Player = player;
        this.LoginName = player.Account?.LoginName ?? string.Empty;
        this.CharacterName = player.SelectedCharacter?.Name ?? player.Name;
        this.GuildId = player.GuildStatus?.GuildId ?? 0;
        this.Team = team;
    }

    /// <summary>Gets the live player reference.</summary>
    public Player Player { get; }

    /// <summary>Gets the account login name.</summary>
    public string LoginName { get; }

    /// <summary>Gets the character name.</summary>
    public string CharacterName { get; }

    /// <summary>Gets the guild identifier when the match started (0 if none).</summary>
    public uint GuildId { get; }

    /// <summary>Gets the assigned team.</summary>
    public ArenaTeam Team { get; }

    /// <summary>Gets or sets the kills scored in this match.</summary>
    public int Kills { get; set; }

    /// <summary>Gets or sets the deaths suffered in this match.</summary>
    public int Deaths { get; set; }

    /// <summary>Gets or sets a value indicating whether the participant has been eliminated.</summary>
    public bool Eliminated { get; set; }

    /// <summary>Gets or sets a value indicating whether the participant forfeited or disconnected.</summary>
    public bool Forfeited { get; set; }

    /// <summary>Gets a value indicating whether this participant can still fight.</summary>
    public bool IsActive => !this.Eliminated && !this.Forfeited;
}
