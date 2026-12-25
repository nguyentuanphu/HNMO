// <copyright file="MiniGameRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.Interfaces;

/// <summary>Stands in for the rules of HNMO for mini games, until HNMO's own file is there.</summary>
public sealed class MiniGameRules : IMiniGameRules
{
    /// <summary>Gets the instance.</summary>
    public static MiniGameRules Instance { get; } = new();

    /// <inheritdoc />
    /// <remarks>The events also open and are announced in the arena. Nobody comes in, because nobody can leave its map.</remarks>
    public bool IsMiniGameAllowed(RealmKind realm, MiniGameDefinition definition) => realm switch
    {
        RealmKind.Classic => definition is { Type: MiniGameType.BloodCastle, GameLevel: >= 1 and <= 6 } or { Type: MiniGameType.DevilSquare, GameLevel: >= 1 and <= 4 },
        _ => true,
    };

    /// <inheritdoc />
    public Item? FindFreeTicket(Player player, MiniGameDefinition miniGameDefinition, byte ticketInventoryIndex)
        => FreeTicketItems.Find(player, miniGameDefinition, ticketInventoryIndex);

    /// <inheritdoc />
    /// <remarks>Missing: the case itself, which only Season 9 has.</remarks>
    public ValueTask<RewardCaseResult> KeepRewardAsync(Player player, Item item, MiniGameType source, int days) => new(RewardCaseResult.Refused);
}
