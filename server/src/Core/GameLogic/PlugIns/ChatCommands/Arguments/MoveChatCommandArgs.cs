// <copyright file="MoveChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>An entry of the warp list, or a character and the place to which a game master sends it.</summary>
public class MoveChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the entry or of the character.</summary>
    [Argument("target")]
    public string Target { get; set; } = string.Empty;

    /// <summary>Gets or sets the number or the name of the map.</summary>
    [Argument("mapIdOrName", false)]
    [ValueReference(ChatCommandValueReference.Map)]
    public string? Map { get; set; }

    /// <summary>Gets or sets the x-coordinate.</summary>
    [Argument("x", false)]
    [ValueReference(ChatCommandValueReference.MapCoordinateX)]
    public byte? X { get; set; }

    /// <summary>Gets or sets the y-coordinate.</summary>
    [Argument("y", false)]
    [ValueReference(ChatCommandValueReference.MapCoordinateY)]
    public byte? Y { get; set; }
}
