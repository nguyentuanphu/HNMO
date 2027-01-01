// <copyright file="ArenaRules.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.Threading;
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

    /// <summary>The F5 sub code of the UI account language sync message (F5 70).</summary>
    public const byte AccountLanguageSubCode = 0x70;

    /// <summary>The F5 sub code of the realm identity / client state request (F5 58), so the Arena answers with its realm identity.</summary>
    public const byte SeasonNineClientRequestSubCode = 0x58;

    /// <summary>
    /// The F5 sub code of the web ticket login (F5 24, <c>HnmoTicketLogin.SubCode</c>). It arrives before the player is logged in,
    /// so the Arena must let it through or a reconnect and the travel to the Arena (which logs in with a ticket) never get F1 01.
    /// A test keeps this equal to the packet's own constant (this project doesn't see the packet definitions).
    /// </summary>
    public const byte TicketLoginSubCode = 0x24;

    /// <summary>
    /// The F5 sub code of the client's device id (F5 71, <c>HnmoClientDevice.SubCode</c>), sent just before the login: the
    /// window limit per computer and device bans count in the Arena too.
    /// </summary>
    public const byte ClientDeviceSubCode = 0x71;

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
    public static bool Active => ActiveForTests.Value ?? HnmoSeasonInstance.IsArena;

    /// <summary>Gets the value which tests set instead of the season of their program.</summary>
    internal static AsyncLocal<bool?> ActiveForTests { get; } = new();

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

    /// <summary>Brings a fighter back who left the map of the battle, whatever way they took.</summary>
    /// <param name="player">The fighter.</param>
    /// <param name="mapNumber">The number of the battle's map.</param>
    /// <param name="gate">The gate of the fighter's team.</param>
    /// <returns><c>true</c>, if they were on another map.</returns>
    internal static async ValueTask<bool> BringBackAsync(Player player, short mapNumber, ExitGate? gate)
    {
        // Without a map the client still loads one.
        if (gate is null || !player.IsAlive || player.IsTeleporting || player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || player.CurrentMap is not { } map || map.Definition.Number == mapNumber)
        {
            return false;
        }

        await player.WarpToAsync(gate).ConfigureAwait(false);
        return true;
    }

    /// <summary>Gets a value indicating whether an HNMO message (F5 sub code 2 and up) is handled in this program.</summary>
    /// <param name="subCode">The sub code.</param>
    /// <returns><c>true</c>, if it's handled: everywhere but the Arena, and in the Arena only the ticket login, the device id, the travel request and the bug report.</returns>
    public static bool AllowsHnmoMessage(byte subCode) => AllowsHnmoMessage(subCode, Active);

    /// <summary>Gets a value indicating whether an HNMO message (F5 sub code 2 and up) is handled.</summary>
    /// <param name="subCode">The sub code.</param>
    /// <param name="arena">Whether the program is the Arena.</param>
    /// <returns><c>true</c>, if it's handled: everywhere but the Arena, and in the Arena only the ticket login, the device id, the travel request, the bug report, the account language sync and the realm identity request.</returns>
    public static bool AllowsHnmoMessage(byte subCode, bool arena) => !arena || subCode is TicketLoginSubCode or ClientDeviceSubCode or ArenaTravelSubCode or BugReportSubCode or AccountLanguageSubCode or SeasonNineClientRequestSubCode;
}
