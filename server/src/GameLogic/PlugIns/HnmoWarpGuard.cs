// <copyright file="HnmoWarpGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions;

/// <summary>
/// The state checks of the warps (M menu, /move, gates, spouse warp, Teleport NPC) (audits 1.10 and 12):
/// alive, not in a duel, no trade, and the target map's own rules.
/// </summary>
public static class HnmoWarpGuard
{
    /// <summary>Why the player can't warp now, in English and Vietnamese; <c>null</c> when it can.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The map it would warp to.</param>
    /// <returns>The refusal, or <c>null</c>.</returns>
    public static (string En, string Vi)? Refusal(Player player, GameMapDefinition target)
    {
        if (!player.IsAlive)
        {
            return ("You can't warp while dead.", "Không thể dịch chuyển khi đã chết.");
        }

        if (player.DuelRoom is { State: DuelState.DuelStarted } duelRoom && duelRoom.IsDuelist(player))
        {
            // Spectators may leave; their room removes them when they leave the duel map.
            return ("You can't warp during a duel.", "Không thể dịch chuyển khi đang đấu tay đôi.");
        }

        var state = player.PlayerState.CurrentState;
        if (state == PlayerState.TradeRequested || state == PlayerState.TradeOpened || state == PlayerState.TradeButtonPressed)
        {
            return ("Close the trade before you warp.", "Hãy đóng giao dịch trước khi dịch chuyển.");
        }

        if (target.TryGetRequirementError(player, out var message))
        {
            return (message, message);
        }

        return null;
    }

    /// <summary>
    /// Why the player cannot retreat or return to safe town now, in English and Vietnamese; <c>null</c> when allowed.
    /// Enforces <see cref="Refusal(Player, GameMapDefinition)"/> plus active mini-game, running Castle Siege, and Arena checks.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The refusal, or <c>null</c>.</returns>
    public static (string En, string Vi)? SafeTownRefusal(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);

        if (!player.IsAlive)
        {
            return ("You can't warp while dead.", "Không thể dịch chuyển khi đã chết.");
        }

        if (player.DuelRoom is { State: DuelState.DuelStarted } duelRoom && duelRoom.IsDuelist(player))
        {
            return ("You can't warp during a duel.", "Không thể dịch chuyển khi đang đấu tay đôi.");
        }

        var state = player.PlayerState.CurrentState;
        if (state == PlayerState.TradeRequested || state == PlayerState.TradeOpened || state == PlayerState.TradeButtonPressed)
        {
            return ("Close the trade before you warp.", "Hãy đóng giao dịch trước khi dịch chuyển.");
        }

        if (player.CurrentMiniGame is not null)
        {
            return ("You can't return to town during an event.", "Không thể về thành khi đang trong sự kiện.");
        }

        if (player.GameContext.PlugInManager.GetPlugIn<CastleSiege.CastleSiegePlugIn>()?.GetContext(player.GameContext) is { CurrentState: CastleSiege.CastleSiegeState.Start })
        {
            return ("You can't return to town during Castle Siege.", "Không thể về thành khi đang Công Thành Chiến.");
        }

        if (Arena.ArenaRules.Active)
        {
            return ("You can't return to town in the Arena.", "Không thể về thành trong Đấu trường.");
        }

        var target = player.SelectedCharacter?.CurrentMap?.SafezoneMap
            ?? player.CurrentMap?.Definition.SafezoneMap;
        if (target is not null && target.TryGetRequirementError(player, out var message))
        {
            return (message, message);
        }

        return null;
    }

    /// <summary>Gets the text of a refusal in the language of the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="refusal">The refusal.</param>
    /// <returns>The text.</returns>
    public static string TextFor(Player player, (string En, string Vi) refusal) =>
        string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase) ? refusal.Vi : refusal.En;
}
