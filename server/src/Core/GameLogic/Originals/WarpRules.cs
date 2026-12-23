// <copyright file="WarpRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Properties;

/// <summary>Stands in for the original rules about warps.</summary>
/// <remarks>Missing: the maps where the families fight. Unconfirmed: the text for a map which the realm doesn't have.</remarks>
public sealed class WarpRules : IWarpRules
{
    /// <summary>Gets the instance.</summary>
    public static WarpRules Instance { get; } = new();

    /// <inheritdoc />
    public string? GetRefusal(Player player, GameMapDefinition map)
    {
        if (!player.IsAlive)
        {
            return Select("You can't warp while you are dead.", "Bạn không thể dịch chuyển khi đã chết.");
        }

        if (player.GetDuelOpponent() is not null)
        {
            return Select("You can't warp during a duel.", "Bạn không thể dịch chuyển khi đang đấu tay đôi.");
        }

        var state = player.PlayerState.CurrentState;
        if (state == PlayerState.TradeRequested || state == PlayerState.TradeOpened || state == PlayerState.TradeButtonPressed)
        {
            return Select("Close the trade before you warp.", "Hãy đóng giao dịch trước khi dịch chuyển.");
        }

        if (!player.GameContext.CharacterRules.IsMapAllowed(player.GameContext.Realm, map))
        {
            return Select("This map isn't available here.", "Bản đồ này không có ở đây.");
        }

        return map.TryGetRequirementError(player, out var error) ? error : null;
    }

    /// <inheritdoc />
    public bool IsBattleZone(GameMapDefinition map) => false;

    private static string Select(string english, string vietnamese)
        => (PlayerMessage.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "vi" ? vietnamese : english;
}
