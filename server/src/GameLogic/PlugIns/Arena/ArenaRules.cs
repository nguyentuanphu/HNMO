// <copyright file="ArenaRules.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using HNMO.Interfaces;

/// <summary>
/// What the HNMO Arena doesn't allow (owner's choice, 2026-11-20): everyone plays the same arena character of their class,
/// so no trade, personal store, dropping or picking up items, moving to other maps, chat commands, cash shop or HNMO's
/// own windows (market, vault pages, mail, ...). The Arena keeps its own database, so nothing there reaches a home server
/// anyway; these rules keep the battles fair. Only the Arena program refuses; every other server is unchanged.
/// </summary>
public static class ArenaRules
{
    /// <summary>The F5 sub code of the Arena travel request (F5 52), the one HNMO window the Arena keeps.</summary>
    public const byte ArenaTravelSubCode = 0x52;

    /// <summary>The F5 sub code of the bug report command (F5 54), which works in the Arena too.</summary>
    public const byte BugReportSubCode = 0x54;

    /// <summary>
    /// The F5 sub code of the web ticket login (F5 24, <c>HnmoTicketLogin.SubCode</c>). It arrives before the player is logged in,
    /// so the Arena must let it through or a reconnect and the travel to the Arena (which logs in with a ticket) never get F1 01.
    /// A test keeps this equal to the packet's own constant (this project doesn't see the packet definitions).
    /// </summary>
    public const byte TicketLoginSubCode = 0x24;

    /// <summary>
    /// The F5 sub code of the client's device id (F5 6E, <c>HnmoClientDevice.SubCode</c>), sent just before the login: the
    /// window limit per computer and device bans count in the Arena too.
    /// </summary>
    public const byte ClientDeviceSubCode = 0x6E;

    /// <summary>What a refusal is about.</summary>
    public enum Action
    {
        /// <summary>A trade.</summary>
        Trade,

        /// <summary>A personal store.</summary>
        Store,

        /// <summary>Dropping an item.</summary>
        Drop,

        /// <summary>Picking up an item.</summary>
        PickUp,

        /// <summary>Moving to another map.</summary>
        Warp,

        /// <summary>A chat command.</summary>
        Command,

        /// <summary>The cash shop.</summary>
        CashShop,

        /// <summary>The vault.</summary>
        Vault,
    }

    /// <summary>Gets a value indicating whether this program is the Arena (its rules apply).</summary>
    public static bool Active => HnmoSeasonInstance.IsArena;

    /// <summary>Refuses an action in the Arena with an EN/VI notice.</summary>
    /// <param name="player">The player.</param>
    /// <param name="action">The action.</param>
    /// <returns><c>true</c>, if it's refused (this is the Arena).</returns>
    public static async ValueTask<bool> RefuseAsync(Player player, Action action)
    {
        if (!Active)
        {
            return false;
        }

        var vi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        var (en, viText) = action switch
        {
            Action.Trade => ("trade", "giao dịch"),
            Action.Store => ("open a store", "mở cửa hàng"),
            Action.Drop => ("drop items", "vứt đồ"),
            Action.PickUp => ("pick up items", "nhặt đồ"),
            Action.Warp => ("go to other maps", "đi bản đồ khác"),
            Action.Command => ("use chat commands", "dùng lệnh chat"),
            Action.CashShop => ("use the cash shop", "dùng cửa hàng xu"),
            _ => ("use the vault", "dùng rương"),
        };
        await player.ShowBlueMessageAsync(vi
            ? $"Trong Đấu trường không thể {viText}: mọi người dùng nhân vật đấu trường giống nhau."
            : $"You can't {en} in the Arena: everyone plays the same arena characters.").ConfigureAwait(false);
        return true;
    }

    /// <summary>Gets a value indicating whether an HNMO message (F5 sub code 2 and up) is handled in this program.</summary>
    /// <param name="subCode">The sub code.</param>
    /// <returns><c>true</c>, if it's handled: everywhere but the Arena, and in the Arena only the ticket login, the device id, the travel request and the bug report.</returns>
    public static bool AllowsHnmoMessage(byte subCode) => AllowsHnmoMessage(subCode, Active);

    /// <summary>Gets a value indicating whether an HNMO message (F5 sub code 2 and up) is handled.</summary>
    /// <param name="subCode">The sub code.</param>
    /// <param name="arena">Whether the program is the Arena.</param>
    /// <returns><c>true</c>, if it's handled: everywhere but the Arena, and in the Arena only the ticket login, the device id, the travel request and the bug report.</returns>
    public static bool AllowsHnmoMessage(byte subCode, bool arena) => !arena || subCode is TicketLoginSubCode or ClientDeviceSubCode or ArenaTravelSubCode or BugReportSubCode;
}
