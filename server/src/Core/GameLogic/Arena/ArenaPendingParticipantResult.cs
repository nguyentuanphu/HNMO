// <copyright file="ArenaPendingParticipantResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Serializable participant summary for a finished Arena match awaiting durable ranking write.</summary>
public sealed class ArenaPendingParticipantResult
{
    /// <summary>Gets or sets the account login name.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the character name.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the guild identifier when the match started (0 if none).</summary>
    public uint GuildId { get; set; }

    /// <summary>Gets or sets the assigned team.</summary>
    public ArenaTeam Team { get; set; }

    /// <summary>Gets or sets the kills scored in the match.</summary>
    public int Kills { get; set; }

    /// <summary>Gets or sets the deaths suffered in the match.</summary>
    public int Deaths { get; set; }

    /// <summary>Gets or sets a value indicating whether the participant forfeited or disconnected.</summary>
    public bool Forfeited { get; set; }
}
