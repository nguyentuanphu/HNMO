// <copyright file="GuildMoveChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A guild and the place to which its members go.</summary>
public class GuildMoveChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the guild.</summary>
    [Argument("guild")]
    [ValueReference(ChatCommandValueReference.GuildName)]
    public string GuildName { get; set; } = string.Empty;

    /// <summary>Gets or sets the number or the name of the map.</summary>
    [Argument("mapIdOrName")]
    [ValueReference(ChatCommandValueReference.Map)]
    public string Map { get; set; } = string.Empty;

    /// <summary>Gets or sets the x-coordinate.</summary>
    [Argument("x", false)]
    [ValueReference(ChatCommandValueReference.MapCoordinateX)]
    public byte? X { get; set; }

    /// <summary>Gets or sets the y-coordinate.</summary>
    [Argument("y", false)]
    [ValueReference(ChatCommandValueReference.MapCoordinateY)]
    public byte? Y { get; set; }
}
