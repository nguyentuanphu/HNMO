// <copyright file="MoveMonsterCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>An object on the map and its new place.</summary>
public class MoveMonsterCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the x-coordinate.</summary>
    [Argument("x")]
    [ValueReference(ChatCommandValueReference.MapCoordinateX)]
    public byte X { get; set; }

    /// <summary>Gets or sets the y-coordinate.</summary>
    [Argument("y")]
    [ValueReference(ChatCommandValueReference.MapCoordinateY)]
    public byte Y { get; set; }

    /// <summary>Gets or sets the number of the object on its map.</summary>
    [Argument("id")]
    [ValueReference(ChatCommandValueReference.ObjectId)]
    public ushort Id { get; set; }
}
