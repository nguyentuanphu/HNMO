// <copyright file="WarpRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;

/// <summary>Stands in for the original rules about warps.</summary>
/// <remarks>Unconfirmed: the text for a map which the realm doesn't have.</remarks>
public sealed class WarpRules : IWarpRules
{
    /// <summary>Gets the instance.</summary>
    public static WarpRules Instance { get; } = new();

    /// <inheritdoc />
    public string? GetRefusal(Player player, GameMapDefinition map)
    {
        if (!player.IsAlive)
        {
            return player.GetText("You can't warp while you are dead.", "Bạn không thể dịch chuyển khi đã chết.");
        }

        if (player.GetDuelOpponent() is not null)
        {
            return player.GetText("You can't warp during a duel.", "Bạn không thể dịch chuyển khi đang đấu tay đôi.");
        }

        var state = player.PlayerState.CurrentState;
        if (state == PlayerState.TradeRequested || state == PlayerState.TradeOpened || state == PlayerState.TradeButtonPressed)
        {
            return player.GetText("Close the trade before you warp.", "Hãy đóng giao dịch trước khi dịch chuyển.");
        }

        if (!player.GameContext.CharacterRules.IsMapAllowed(player.GameContext.Realm, map))
        {
            return player.GetText("This map isn't available here.", "Bản đồ này không có ở đây.");
        }

        return map.TryGetRequirementError(player, out var error) ? error : null;
    }
}
