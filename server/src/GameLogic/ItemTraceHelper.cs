// <copyright file="ItemTraceHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Helpers for K4 item origin and valuable-item movement tracking. Every method only queues a record for the
/// background writer of <see cref="ItemTraceRegistry"/>: no database call on the game thread, and no exception
/// reaches the game action.
/// </summary>
public static class ItemTraceHelper
{
    /// <summary>Origins of low-value floor drops, written only when a player picks the item up.</summary>
    private static readonly ConditionalWeakTable<Item, ItemOriginRecord> PendingFloorOrigins = new();

    /// <summary>Origins of items whose creation is only real once a save went through (new characters).</summary>
    private static readonly ConditionalWeakTable<Item, ItemOriginRecord> PendingSaveOrigins = new();

    /// <summary>How many origins were ever put in <see cref="PendingSaveOrigins"/>; lets a save skip the lookup when none were.</summary>
    private static int pendingSaveOriginsEver;

    /// <summary>
    /// Returns whether <paramref name="item"/> qualifies as valuable (K4): excellent, ancient, socket, +9 and above,
    /// jewels, wings, a time-limited item, or an admin-made/gift item. Decided from the item itself and the in-memory admin-made flag;
    /// no database read.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><see langword="true"/> if valuable.</returns>
    public static bool IsValuable(Item? item)
    {
        if (item?.Definition is null)
        {
            return false;
        }

        if (item.IsTimeLimited())
        {
            // Bought in the cash shop for a time: the trace shows when it was delivered and when it ended.
            return true;
        }

        return ItemTraceRegistry.IsValuable(
            item.Definition.Group,
            item.Definition.Number,
            item.Level,
            item.IsExcellent(),
            item.IsAncient(),
            item.SocketCount,
            ItemTraceRegistry.IsAdminMade(item.Serial));
    }

    /// <summary>Assigns a serial and queues an origin record for <paramref name="item"/>.</summary>
    /// <param name="item">The created item.</param>
    /// <param name="sourceKind">Origin kind (see <see cref="ItemOriginKinds"/>).</param>
    /// <param name="sourceDetail">Detail string.</param>
    /// <param name="owner">The player who receives the item, if any.</param>
    /// <param name="mapName">Optional map name (monster drops).</param>
    /// <param name="monsterName">Optional monster name (monster drops).</param>
    /// <param name="adminUser">Optional admin login name.</param>
    /// <param name="giftId">Optional gift batch ID.</param>
    /// <param name="reason">Optional admin reason.</param>
    public static void RecordOrigin(
        Item? item,
        string sourceKind,
        string sourceDetail,
        Player? owner = null,
        string? mapName = null,
        string? monsterName = null,
        string? adminUser = null,
        Guid? giftId = null,
        string? reason = null)
    {
        try
        {
            if (CreateOrigin(item, sourceKind, sourceDetail, owner?.Account?.LoginName, owner?.SelectedCharacter?.Name, mapName, monsterName, adminUser, giftId, reason) is { } origin)
            {
                ItemTraceRegistry.RecordOrigin(origin);
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>Assigns a serial and queues an origin record for an item whose owner is known by name only (no player object).</summary>
    /// <param name="item">The created item.</param>
    /// <param name="sourceKind">Origin kind (see <see cref="ItemOriginKinds"/>).</param>
    /// <param name="sourceDetail">Detail string.</param>
    /// <param name="ownerAccount">The receiving account, if known.</param>
    /// <param name="ownerCharacter">The receiving character, if known.</param>
    public static void RecordOriginFor(Item? item, string sourceKind, string sourceDetail, string? ownerAccount, string? ownerCharacter)
    {
        try
        {
            if (CreateOrigin(item, sourceKind, sourceDetail, ownerAccount, ownerCharacter, null, null, null, null, null) is { } origin)
            {
                ItemTraceRegistry.RecordOrigin(origin);
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>
    /// Assigns a serial to <paramref name="item"/> now and returns its origin without queuing it; the caller queues it
    /// after its save (<see cref="ItemTraceRegistry.RecordOriginsAsync"/>).
    /// </summary>
    /// <param name="item">The created item.</param>
    /// <param name="sourceKind">Origin kind (see <see cref="ItemOriginKinds"/>).</param>
    /// <param name="sourceDetail">Detail string.</param>
    /// <param name="ownerAccount">The receiving account, if known.</param>
    /// <param name="ownerCharacter">The receiving character, if known.</param>
    /// <returns>The origin, or <see langword="null"/> if the item has no definition or something failed.</returns>
    public static ItemOriginRecord? PrepareOrigin(Item? item, string sourceKind, string sourceDetail, string? ownerAccount, string? ownerCharacter)
    {
        try
        {
            return CreateOrigin(item, sourceKind, sourceDetail, ownerAccount, ownerCharacter, null, null, null, null, null);
        }
        catch
        {
            // Tracing never stops a game action.
            return null;
        }
    }

    /// <summary>
    /// Assigns a serial to <paramref name="item"/> now and keeps its origin until <see cref="CommitPendingOrigins"/> is called
    /// after a successful save. An item of a save that fails (a taken character name) never gets an origin.
    /// </summary>
    /// <param name="item">The created item.</param>
    /// <param name="sourceKind">Origin kind (see <see cref="ItemOriginKinds"/>).</param>
    /// <param name="sourceDetail">Detail string.</param>
    /// <param name="ownerAccount">The receiving account, if known.</param>
    /// <param name="ownerCharacter">The receiving character, if known.</param>
    public static void RecordOriginAfterSave(Item? item, string sourceKind, string sourceDetail, string? ownerAccount, string? ownerCharacter)
    {
        try
        {
            if (CreateOrigin(item, sourceKind, sourceDetail, ownerAccount, ownerCharacter, null, null, null, null, null) is { } origin)
            {
                PendingSaveOrigins.AddOrUpdate(item!, origin);
                Interlocked.Increment(ref pendingSaveOriginsEver);
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>Queues the origins kept by <see cref="RecordOriginAfterSave"/> for <paramref name="items"/>; call it only after the save went through.</summary>
    /// <param name="items">The saved items.</param>
    public static void CommitPendingOrigins(IEnumerable<Item>? items)
    {
        try
        {
            if (items is null || Volatile.Read(ref pendingSaveOriginsEver) == 0)
            {
                return;
            }

            foreach (var item in items.ToList())
            {
                if (PendingSaveOrigins.TryGetValue(item, out var origin))
                {
                    PendingSaveOrigins.Remove(item);
                    ItemTraceRegistry.RecordOrigin(origin);
                }
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>Forgets the origins kept by <see cref="RecordOriginAfterSave"/> for <paramref name="items"/>, whose save failed.</summary>
    /// <param name="items">The items which weren't saved.</param>
    public static void DiscardPendingOrigins(IEnumerable<Item>? items)
    {
        try
        {
            foreach (var item in items?.ToList() ?? [])
            {
                PendingSaveOrigins.Remove(item);
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>Queues the origin of an item that a game master, an admin or a gift created, from its K3 gift tag.</summary>
    /// <param name="item">The created item.</param>
    /// <param name="tag">The K3 gift tag (granted by, gift id, reason, source).</param>
    /// <param name="ownerAccount">The receiving account.</param>
    /// <param name="ownerCharacter">The receiving character.</param>
    public static void RecordGiftOrigin(Item? item, GiftItemTag tag, string? ownerAccount, string? ownerCharacter)
    {
        try
        {
            if (tag is null || item is null)
            {
                return;
            }

            var kind = tag.Source switch
            {
                "GiftBox" => ItemOriginKinds.GiftBox,
                "GiftCode" => ItemOriginKinds.GiftCode,
                "AccountEditor" => ItemOriginKinds.AccountEditor,
                "AdminAddItem" or "AdminPanelGiveItem" => ItemOriginKinds.AdminAddItem,
                _ => ItemOriginKinds.GameMaster,
            };
            var adminUser = string.IsNullOrWhiteSpace(tag.GrantedBy) ? "(unknown admin)" : tag.GrantedBy;
            if (CreateOrigin(item, kind, tag.Source, ownerAccount, ownerCharacter, null, null, adminUser, tag.GiftId, tag.Reason) is { } origin)
            {
                ItemTraceRegistry.RecordOrigin(origin);
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>
    /// Records the origin of a monster drop. A valuable item gets its origin now; a low-value item only when a player
    /// picks it up (<see cref="OnPickedUp"/>), so items nobody takes don't fill the table.
    /// </summary>
    /// <param name="item">The dropped item.</param>
    /// <param name="monsterName">The monster.</param>
    /// <param name="mapName">The map.</param>
    public static void RecordMonsterDrop(Item? item, string monsterName, string? mapName)
        => RecordFloorDrop(item, ItemOriginKinds.MonsterDrop, monsterName, mapName, monsterName);

    /// <summary>
    /// Records the origin of an item an event puts on the ground (Crywolf reward, Imperial Guardian fragments, MuRummy
    /// card pieces). Like <see cref="RecordMonsterDrop"/>: a valuable item gets its origin now, a low-value item when a
    /// player picks it up.
    /// </summary>
    /// <param name="item">The dropped item.</param>
    /// <param name="sourceKind">Origin kind (see <see cref="ItemOriginKinds"/>).</param>
    /// <param name="sourceDetail">Detail string.</param>
    /// <param name="mapName">The map.</param>
    /// <param name="monsterName">The monster whose death dropped it, if any.</param>
    public static void RecordFloorDrop(Item? item, string sourceKind, string sourceDetail, string? mapName, string? monsterName = null)
    {
        try
        {
            if (CreateOrigin(item, sourceKind, sourceDetail, null, null, mapName, monsterName, null, null, null) is not { } origin)
            {
                return;
            }

            if (IsValuable(item))
            {
                ItemTraceRegistry.RecordOrigin(origin);
            }
            else
            {
                PendingFloorOrigins.AddOrUpdate(item!, origin);
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>Writes the waiting origin of a low-value floor drop when a player picks it up, and the pickup move of a valuable item.</summary>
    /// <param name="item">The picked up item.</param>
    /// <param name="player">The player.</param>
    /// <param name="mapName">The map.</param>
    public static void OnPickedUp(Item? item, Player player, string mapName)
    {
        try
        {
            if (item is null)
            {
                return;
            }

            if (PendingFloorOrigins.TryGetValue(item, out var pending))
            {
                PendingFloorOrigins.Remove(item);
                ItemTraceRegistry.RecordOrigin(pending with { OwnerAccount = player.Account?.LoginName, OwnerCharacter = player.SelectedCharacter?.Name });
            }

            RecordMove(item, ItemMoveKinds.Pickup, player, details: mapName);
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>Queues a movement event if <paramref name="item"/> is valuable.</summary>
    /// <param name="item">The moved item.</param>
    /// <param name="eventKind">Move kind (see <see cref="ItemMoveKinds"/>).</param>
    /// <param name="actor">Acting player, if any.</param>
    /// <param name="targetAccount">Target/partner account, if any.</param>
    /// <param name="targetCharacter">Target/partner character, if any.</param>
    /// <param name="details">Additional details.</param>
    public static void RecordMove(
        Item? item,
        string eventKind,
        Player? actor,
        string? targetAccount = null,
        string? targetCharacter = null,
        string details = "")
        => RecordMove(item, eventKind, actor?.Account?.LoginName, actor?.SelectedCharacter?.Name, targetAccount, targetCharacter, details);

    /// <summary>Queues a movement event if <paramref name="item"/> is valuable (actor given by name, e.g. market or mail).</summary>
    /// <param name="item">The moved item.</param>
    /// <param name="eventKind">Move kind (see <see cref="ItemMoveKinds"/>).</param>
    /// <param name="actorAccount">Acting account.</param>
    /// <param name="actorCharacter">Acting character.</param>
    /// <param name="targetAccount">Target/partner account, if any.</param>
    /// <param name="targetCharacter">Target/partner character, if any.</param>
    /// <param name="details">Additional details.</param>
    public static void RecordMove(
        Item? item,
        string eventKind,
        string? actorAccount,
        string? actorCharacter,
        string? targetAccount,
        string? targetCharacter,
        string details)
    {
        try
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
                    actorAccount,
                    actorCharacter,
                    targetAccount,
                    targetCharacter,
                    details ?? string.Empty,
                    DateTimeOffset.UtcNow),
                isValuable: true);
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    /// <summary>Captures the chaos machine content before a mix, with each item's value at that time.</summary>
    /// <param name="items">The items in the chaos machine.</param>
    /// <returns>The captured inputs.</returns>
    public static IReadOnlyList<(Item Item, Guid? Serial, bool Valuable)> CaptureMixInputs(IEnumerable<Item>? items)
    {
        try
        {
            return (items ?? []).Select(item => (item, item.Serial, IsValuable(item))).ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// Records a chaos mix (K4, whether or not the activity log is on): every new item gets a <see cref="ItemOriginKinds.ChaosMix"/>
    /// origin that names the serials of the valuable inputs, and every valuable input that is gone gets a
    /// <see cref="ItemMoveKinds.Delete"/> move.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="recipe">The recipe name.</param>
    /// <param name="result">The crafting result.</param>
    /// <param name="before">The inputs from <see cref="CaptureMixInputs"/>.</param>
    /// <param name="after">The chaos machine content after the mix, plus the result item.</param>
    public static void RecordChaosMix(Player player, string recipe, string result, IReadOnlyList<(Item Item, Guid? Serial, bool Valuable)> before, IEnumerable<Item> after)
    {
        try
        {
            var afterList = after.ToList();
            var inputSerials = string.Join(",", before.Where(b => b.Valuable && b.Serial is not null).Select(b => b.Serial!.Value.ToString("N")));
            foreach (var created in afterList.Where(a => !before.Any(b => ReferenceEquals(b.Item, a))))
            {
                var detail = inputSerials.Length == 0 ? $"{recipe}: {result}" : $"{recipe}: {result}; inputs {inputSerials}";
                RecordOrigin(created, ItemOriginKinds.ChaosMix, detail, player);
            }

            foreach (var (item, serial, valuable) in before)
            {
                if (!valuable || serial is not { } id || afterList.Any(a => ReferenceEquals(a, item)))
                {
                    continue;
                }

                ItemTraceRegistry.RecordMove(
                    new ItemTraceEvent(Guid.NewGuid(), id, ItemMoveKinds.Delete, player.Account?.LoginName, player.SelectedCharacter?.Name, null, null, $"Used up in chaos mix {recipe} ({result})", DateTimeOffset.UtcNow),
                    isValuable: true);
            }
        }
        catch
        {
            // Tracing never stops a game action.
        }
    }

    private static ItemOriginRecord? CreateOrigin(
        Item? item,
        string sourceKind,
        string sourceDetail,
        string? ownerAccount,
        string? ownerCharacter,
        string? mapName,
        string? monsterName,
        string? adminUser,
        Guid? giftId,
        string? reason)
    {
        if (item?.Definition is null)
        {
            return null;
        }

        var serial = item.EnsureSerial();
        var itemName = item.Definition.Name.ValueInNeutralLanguage ?? $"{item.Definition.Group}:{item.Definition.Number}";
        return new ItemOriginRecord(
            serial,
            sourceKind,
            sourceDetail ?? string.Empty,
            mapName,
            monsterName,
            adminUser,
            giftId,
            DateTimeOffset.UtcNow,
            item.Definition.Group,
            item.Definition.Number,
            item.Level,
            itemName,
            reason,
            ownerAccount,
            ownerCharacter);
    }
}
