// <copyright file="ItemTraceHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Helpers for K4 item origin and valuable-item movement tracking.
/// </summary>
public static class ItemTraceHelper
{
    /// <summary>
    /// Returns whether <paramref name="item"/> qualifies as valuable (K4):
    /// excellent, ancient, socket, +9+, jewels, wings, or any admin-made/gift item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><see langword="true"/> if valuable.</returns>
    public static bool IsValuable(Item? item)
    {
        if (item?.Definition is null)
        {
            return false;
        }

        return ItemTraceRegistry.IsValuable(
            item.Definition.Group,
            item.Definition.Number,
            item.Level,
            item.IsExcellent(),
            item.IsAncient(),
            item.SocketCount,
            ItemTraceRegistry.GetOrigin(item.Serial)?.AdminUser is not null);
    }

    /// <summary>Assigns a serial and writes an origin record for <paramref name="item"/>.</summary>
    /// <param name="item">The created item.</param>
    /// <param name="sourceKind">Origin kind (MonsterDrop, Quest, Event, ChaosMix, Shop, StarterKit, GiftBox, GiftCode, GmChatCommand, AdminPanelGiveItem).</param>
    /// <param name="sourceDetail">Detail string.</param>
    /// <param name="mapName">Optional map name (monster drops).</param>
    /// <param name="monsterName">Optional monster name (monster drops).</param>
    /// <param name="adminUser">Optional admin login name.</param>
    /// <param name="giftId">Optional gift batch ID.</param>
    public static void RecordOrigin(
        Item item,
        string sourceKind,
        string sourceDetail,
        string? mapName = null,
        string? monsterName = null,
        string? adminUser = null,
        Guid? giftId = null)
    {
        if (item?.Definition is null)
        {
            return;
        }

        var serial = item.EnsureSerial();
        var itemName = item.Definition.Name.ValueInNeutralLanguage ?? $"{item.Definition.Group}:{item.Definition.Number}";
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(
            serial,
            sourceKind,
            sourceDetail,
            mapName,
            monsterName,
            adminUser,
            giftId,
            DateTimeOffset.UtcNow,
            item.Definition.Group,
            item.Definition.Number,
            item.Level,
            itemName));
    }

    /// <summary>Records a movement event if <paramref name="item"/> is valuable.</summary>
    /// <param name="item">The moved item.</param>
    /// <param name="eventKind">Move kind (Trade, PersonalStore, Market, Warehouse, Drop, Pickup, Mail, Delete).</param>
    /// <param name="actor">Acting player, if any.</param>
    /// <param name="targetAccount">Target/partner account, if any.</param>
    /// <param name="targetCharacter">Target/partner character, if any.</param>
    /// <param name="details">Additional details.</param>
    public static void RecordMove(
        Item item,
        string eventKind,
        Player? actor,
        string? targetAccount = null,
        string? targetCharacter = null,
        string details = "")
    {
        if (item is null || !IsValuable(item))
        {
            return;
        }

        var serial = item.EnsureSerial();
        ItemTraceRegistry.RecordMove(
            new ItemTraceEvent(
                Guid.NewGuid(),
                serial,
                eventKind,
                actor?.Account?.LoginName,
                actor?.Name,
                targetAccount,
                targetCharacter,
                details,
                DateTimeOffset.UtcNow),
            isValuable: true);
    }
}
