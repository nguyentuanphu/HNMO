// <copyright file="MiniGameEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>Everything that decides whether a player can enter a mini game.</summary>
public sealed record MiniGameEntry
{
    /// <summary>Gets a value indicating whether the mini game is available on this server.</summary>
    public bool IsAvailable { get; init; }

    /// <summary>Gets a value indicating whether the player is already in a mini game.</summary>
    public bool IsInMiniGame { get; init; }

    /// <summary>Gets a value indicating whether the class of the character doesn't fit, because of the third class.</summary>
    public bool IsClassRefused { get; init; }

    /// <summary>Gets a value indicating whether the player trades, talks to another NPC, is dead or in a duel.</summary>
    public bool IsBusy { get; init; }

    /// <summary>Gets the level of the character.</summary>
    public int Level { get; init; }

    /// <summary>Gets the lowest level for this character.</summary>
    public int MinimumLevel { get; init; }

    /// <summary>Gets the highest level for this character.</summary>
    public int MaximumLevel { get; init; }

    /// <summary>Gets a value indicating whether the character fulfills the requirements of the map.</summary>
    public bool FulfillsMapRequirements { get; init; }

    /// <summary>Gets a value indicating whether the player has a ticket, or needs none.</summary>
    public bool HasTicket { get; init; }

    /// <summary>Gets the money of the player.</summary>
    public int Money { get; init; }

    /// <summary>Gets the fee.</summary>
    public int Fee { get; init; }

    /// <summary>Gets a value indicating whether the character is an outlaw and this mini game doesn't let them in.</summary>
    public bool IsRefusedAsOutlaw { get; init; }

    /// <summary>Gets a value indicating whether a guild war of the player is agreed or runs.</summary>
    public bool IsInGuildWar { get; init; }

    /// <summary>Gets a value indicating whether players can enter now.</summary>
    public bool IsOpen { get; init; }

    /// <summary>Checks all conditions. The first one which isn't fulfilled gives the answer.</summary>
    /// <remarks>Whether there is a free place is left to the game itself, because others enter at the same moment.</remarks>
    /// <returns>The answer.</returns>
    public EnterResult Check()
    {
        return this switch
        {
            { IsAvailable: false } or { IsInMiniGame: true } or { IsClassRefused: true } or { IsBusy: true } => EnterResult.Failed,
            _ when this.Level < this.MinimumLevel => EnterResult.CharacterLevelTooLow,
            _ when this.Level > this.MaximumLevel => EnterResult.CharacterLevelTooHigh,
            { FulfillsMapRequirements: false } or { HasTicket: false } => EnterResult.Failed,
            _ when this.Money < this.Fee => EnterResult.NotEnoughMoney,
            { IsRefusedAsOutlaw: true } => EnterResult.PlayerKillerCantEnter,
            { IsInGuildWar: true } => EnterResult.Failed,
            { IsOpen: false } => EnterResult.NotOpen,
            _ => EnterResult.Success,
        };
    }
}
