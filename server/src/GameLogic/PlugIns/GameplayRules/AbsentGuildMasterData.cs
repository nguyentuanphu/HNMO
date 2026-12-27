// <copyright file="AbsentGuildMasterData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

/// <summary>The data of the <see cref="AbsentGuildMasterStore"/>.</summary>
public sealed class AbsentGuildMasterData
{
    /// <summary>Gets or sets the last day on which the server ran (<see cref="DateOnly.DayNumber"/>).</summary>
    public int LastDay { get; set; }

    /// <summary>Gets or sets the number of days on which the server ran since the rule was switched on.</summary>
    public int RunDays { get; set; }

    /// <summary>Gets or sets the members by the guild's persistent identifier and by name.</summary>
    public Dictionary<Guid, Dictionary<string, Member>> Guilds { get; set; } = [];

    /// <summary>Gets or sets the messages which a character gets when it's in the game the next time, by name.</summary>
    public Dictionary<string, Notice> Notices { get; set; } = [];

    /// <summary>A member of a guild.</summary>
    /// <param name="LastDay">The day on which it was last in the game, counted like <see cref="RunDays"/>.</param>
    /// <param name="Level">Its level at that time; 0 when it wasn't seen in the game yet.</param>
    public sealed record Member(int LastDay, int Level);

    /// <summary>The message about a new guild master.</summary>
    /// <param name="OldMaster">The name of the old guild master.</param>
    /// <param name="NewMaster">The name of the new guild master.</param>
    /// <param name="Days">The days for which the old guild master was away.</param>
    public sealed record Notice(string OldMaster, string NewMaster, int Days);
}
