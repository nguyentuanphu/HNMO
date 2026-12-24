// <copyright file="IdCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>An object on the map.</summary>
public class IdCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the number of the object on its map.</summary>
    [Argument("id")]
    [ValueReference(ChatCommandValueReference.ObjectId)]
    public ushort Id { get; set; }
}
