// <copyright file="GuildListEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A member in the list of a guild.</summary>
public class GuildListEntry
{
    /// <summary>Gets or sets the name of the character.</summary>
    public string? PlayerName { get; set; }

    /// <summary>Gets or sets the identifier of the game server or a value of <see cref="SpecialServerId"/>.</summary>
    public byte ServerId { get; set; }

    /// <summary>Gets or sets the position.</summary>
    public GuildPosition PlayerPosition { get; set; }
}
