// <copyright file="Player.Gens.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <content>The gens to which the character belongs.</content>
public partial class Player
{
    /// <summary>Gets or sets what the character is in its gens, if it has ever been in one.</summary>
    /// <remarks>It's loaded when the character comes into the world, belongs to the stored data of the player and is saved with it.</remarks>
    public GensMember? GensMember { get; set; }

    /// <summary>Gets the counted kills of members of the other gens, by the id of the victim. They are also saved with the player.</summary>
    internal Dictionary<Guid, GensAbuse> GensKills { get; } = [];

    /// <summary>Gets or sets the rank and the place in the ranking which the client knows.</summary>
    internal (byte Rank, int Position)? ShownGensRank { get; set; }
}
