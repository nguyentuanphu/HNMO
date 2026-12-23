// <copyright file="Player.Gens.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <content>The gens to which the character belongs.</content>
public partial class Player
{
    /// <summary>Gets or sets what the character is in its gens, if it has ever been in one.</summary>
    /// <remarks>Missing: it isn't loaded when the character comes into the world. Unconfirmed: that the player keeps it.</remarks>
    public GensMember? GensMember { get; set; }
}
