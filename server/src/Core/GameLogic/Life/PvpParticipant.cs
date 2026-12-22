// <copyright file="PvpParticipant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// What the rules for fights between players need to know about one of the two players.
/// </summary>
/// <param name="State">The hero state.</param>
public sealed record PvpParticipant(HeroState State = HeroState.Normal)
{
    /// <summary>Gets the duel in which the player is one of the two duelists. <c>null</c> for everyone else.</summary>
    public object? Duel { get; init; }

    /// <summary>Gets the side in a castle siege, or <c>null</c>.</summary>
    public int? SiegeSide { get; init; }

    /// <summary>Gets the gens, or <c>null</c>.</summary>
    public int? Gens { get; init; }

    /// <summary>Gets a value indicating whether the player is in a mini game which allows player killing.</summary>
    public bool IsInPlayerKillingGame { get; init; }
}
