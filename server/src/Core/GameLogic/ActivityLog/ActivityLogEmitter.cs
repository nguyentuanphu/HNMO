// <copyright file="ActivityLogEmitter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.NPC;

/// <summary>Non-blocking helpers emitting live gameplay events into <see cref="IGameContext.ActivityLog"/>.</summary>
internal static class ActivityLogEmitter
{
    private const short CastleSiegeMapNumber = 30;

    /// <summary>Classifies the combat mode for a player defeat.</summary>
    /// <param name="victim">The defeated player.</param>
    /// <param name="attacker">The attacking combatant, if any.</param>
    /// <returns>One of <c>duel</c>, <c>arena</c>, <c>castle siege</c>, <c>mini-game</c>, <c>guild war</c>, or <c>field</c>.</returns>
    public static string ClassifyCombatMode(Player victim, ICombatant? attacker = null)
    {
        var attackerPlayer = ResolveOwningPlayer(attacker);
        if (victim.DuelRoom is not null || attackerPlayer?.DuelRoom is not null)
        {
            return "duel";
        }

        if (victim.GameContext.Realm == RealmKind.Arena)
        {
            return "arena";
        }

        if (victim.CurrentMap?.Definition.Number == CastleSiegeMapNumber
            && CastleSiegePlugIn.GetContext(victim.GameContext)?.Battle is { IsRunning: true })
        {
            return "castle siege";
        }

        if (victim.CurrentMiniGame is not null)
        {
            return "mini-game";
        }

        if (victim.IsInGuildWar || attackerPlayer?.IsInGuildWar == true)
        {
            return "guild war";
        }

        return "field";
    }

    /// <summary>Creates an <see cref="ActivityItemSnapshot"/> safely, returning <c>null</c> for <c>null</c> items.</summary>
    /// <param name="item">The item to snapshot.</param>
    /// <returns>The snapshot, or <c>null</c>.</returns>
    public static ActivityItemSnapshot? TrySnapshot(Item? item)
        => item is null ? null : ActivityItemSnapshot.FromItem(item);

    /// <summary>Snapshots a sequence of items, skipping nulls.</summary>
    /// <param name="items">The items to snapshot.</param>
    /// <returns>The captured snapshots.</returns>
    public static IReadOnlyList<ActivityItemSnapshot> SnapshotMany(IEnumerable<Item>? items)
    {
        if (items is null)
        {
            return [];
        }

        var list = new List<ActivityItemSnapshot>();
        foreach (var item in items)
        {
            if (item is not null)
            {
                list.Add(ActivityItemSnapshot.FromItem(item));
            }
        }

        return list;
    }

    /// <summary>Emits a completed direct player-to-player trade.</summary>
    /// <param name="first">The first trader.</param>
    /// <param name="second">The second trader.</param>
    /// <param name="toSecond">Items transferred from <paramref name="first"/> to <paramref name="second"/>.</param>
    /// <param name="toFirst">Items transferred from <paramref name="second"/> to <paramref name="first"/>.</param>
    /// <param name="firstMoney">Zen given by <paramref name="first"/>.</param>
    /// <param name="secondMoney">Zen given by <paramref name="second"/>.</param>
    public static void EmitTrade(
        Player first,
        Player second,
        IReadOnlyList<Item> toSecond,
        IReadOnlyList<Item> toFirst,
        int firstMoney,
        int secondMoney)
    {
        var givenSnaps = SnapshotMany(toSecond);
        var receivedSnaps = SnapshotMany(toFirst);
        var summary = BuildSummary(givenSnaps, receivedSnaps, firstMoney > 0 || secondMoney > 0 ? $"Zen {firstMoney}/{secondMoney}" : "Trade");
        TryEnqueue(
            first,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.Trade,
                PartnerAccount = second.Account?.LoginName,
                PartnerCharacter = second.SelectedCharacter?.Name,
                ItemSummary = summary,
                OriginSerials = CollectSerials(givenSnaps, receivedSnaps),
                BeforeItems = givenSnaps,
                AfterItems = receivedSnaps,
                ZenChange = (long)secondMoney - firstMoney,
                Details = $"GivenZen={firstMoney};ReceivedZen={secondMoney}",
                IsBot = IsBot(first) || IsBot(second),
            });
    }

    /// <summary>Emits a floor drop event.</summary>
    /// <param name="player">The dropping player.</param>
    /// <param name="droppedItem">The exact dropped item copy (with dropped durability).</param>
    /// <param name="partialDrop">Whether only one piece was dropped from a stack.</param>
    public static void EmitFloorDrop(Player player, Item droppedItem, bool partialDrop)
    {
        var snap = ActivityItemSnapshot.FromItem(droppedItem);
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.FloorDrop,
                ItemSummary = snap.Description,
                OriginSerials = CollectSerials([snap]),
                BeforeItems = [snap],
                Details = partialDrop ? "PartialDrop" : null,
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a floor pickup event (including partial stack merges).</summary>
    /// <param name="player">The picking-up player.</param>
    /// <param name="pickedItem">The picked-up item.</param>
    /// <param name="stackMerged">Whether the picked-up item merged onto an existing stack.</param>
    public static void EmitFloorPickup(Player player, Item pickedItem, bool stackMerged)
    {
        var snap = ActivityItemSnapshot.FromItem(pickedItem);
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.FloorPickup,
                ItemSummary = snap.Description,
                OriginSerials = CollectSerials([snap]),
                AfterItems = [snap],
                PickupQuantity = snap.Quantity,
                Details = stackMerged ? "StackMerge" : null,
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a merchant item purchase.</summary>
    /// <param name="player">The buying player.</param>
    /// <param name="boughtItem">The newly created bag item.</param>
    /// <param name="price">The Zen paid.</param>
    /// <param name="merchant">The merchant NPC.</param>
    public static void EmitMerchantBuy(Player player, Item boughtItem, long price, NonPlayerCharacter merchant)
    {
        var snap = ActivityItemSnapshot.FromItem(boughtItem);
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.MerchantBuy,
                PartnerCharacter = merchant.Definition.Designation.ValueInNeutralLanguage,
                ItemSummary = snap.Description,
                OriginSerials = CollectSerials([snap]),
                AfterItems = [snap],
                ZenChange = -price,
                Details = $"Npc={merchant.Definition.Number}",
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a merchant item sale.</summary>
    /// <param name="player">The selling player.</param>
    /// <param name="soldSnapshot">The copied item captured prior to deletion.</param>
    /// <param name="price">The Zen received.</param>
    /// <param name="merchant">The merchant NPC.</param>
    public static void EmitMerchantSell(Player player, Item soldSnapshot, long price, NonPlayerCharacter merchant)
    {
        var snap = ActivityItemSnapshot.FromItem(soldSnapshot);
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.MerchantSell,
                PartnerCharacter = merchant.Definition.Designation.ValueInNeutralLanguage,
                ItemSummary = snap.Description,
                OriginSerials = CollectSerials([snap]),
                BeforeItems = [snap],
                ZenChange = price,
                Details = $"Npc={merchant.Definition.Number}",
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a completed personal store sale.</summary>
    /// <param name="seller">The store owner.</param>
    /// <param name="buyer">The buyer.</param>
    /// <param name="item">The sold item.</param>
    /// <param name="price">The store price.</param>
    public static void EmitPersonalStoreSale(Player seller, Player buyer, Item item, ShopPrice price)
    {
        var snap = ActivityItemSnapshot.FromItem(item);
        var priceDetail = price.IsMoney
            ? $"Zen={price.Amount}"
            : price.CoinType is { } coinType
                ? $"{coinType}={price.Amount}"
                : $"Item={price.Item?.Group}:{price.Item?.Number}x{price.Amount}";
        TryEnqueue(
            seller,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.PersonalStoreSale,
                PartnerAccount = buyer.Account?.LoginName,
                PartnerCharacter = buyer.SelectedCharacter?.Name,
                ItemSummary = snap.Description,
                OriginSerials = CollectSerials([snap]),
                BeforeItems = [snap],
                AfterItems = [snap],
                ZenChange = price.IsMoney ? price.Amount : 0,
                Details = priceDetail,
                IsBot = IsBot(seller) || IsBot(buyer),
            });
    }

    /// <summary>Emits a crafting or Chaos Machine mix attempt.</summary>
    /// <param name="player">The crafting player.</param>
    /// <param name="mixTypeId">The recipe number.</param>
    /// <param name="result">The mix result.</param>
    /// <param name="beforeItems">Pre-mix window item snapshots.</param>
    /// <param name="resultItem">The resulting item, if any.</param>
    public static void EmitCraftingMix(
        Player player,
        byte mixTypeId,
        CraftingResult result,
        IReadOnlyList<ActivityItemSnapshot> beforeItems,
        Item? resultItem)
    {
        var afterSnaps = resultItem is null ? [] : new[] { ActivityItemSnapshot.FromItem(resultItem) };
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.CraftingMix,
                ItemSummary = BuildSummary(beforeItems, afterSnaps, $"Mix #{mixTypeId}"),
                OriginSerials = CollectSerials(beforeItems, afterSnaps),
                BeforeItems = beforeItems,
                AfterItems = afterSnaps,
                Details = $"Mix={mixTypeId};Result={result}",
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits an explicit reward or coin grant.</summary>
    /// <param name="player">The recipient player.</param>
    /// <param name="zen">Zen granted.</param>
    /// <param name="coins">Coins granted.</param>
    /// <param name="coinType">Coin currency type.</param>
    /// <param name="afterItems">Granted item snapshots.</param>
    /// <param name="reason">Grant reason text.</param>
    public static void EmitGrant(
        Player player,
        int zen,
        int coins,
        CashShopCoinType coinType,
        IReadOnlyList<ActivityItemSnapshot> afterItems,
        string? reason)
    {
        var details = coins > 0 ? $"{reason ?? "Reward"} ({coins} {coinType})" : reason ?? "Reward";
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.Grant,
                ItemSummary = BuildSummary([], afterItems, details),
                OriginSerials = CollectSerials(afterItems),
                AfterItems = afterItems,
                ZenChange = zen,
                Details = details,
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a player defeat classified by combat mode.</summary>
    /// <param name="victim">The defeated player.</param>
    /// <param name="killer">The killer combatant.</param>
    public static void EmitPlayerDefeat(Player victim, ICombatant killer)
    {
        var killerPlayer = ResolveOwningPlayer(killer);
        var mode = ClassifyCombatMode(victim, killer);
        TryEnqueue(
            victim,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.PlayerDefeat,
                PartnerAccount = killerPlayer?.Account?.LoginName,
                PartnerCharacter = killerPlayer?.SelectedCharacter?.Name ?? (killer as NonPlayerCharacter)?.Definition.Designation.ValueInNeutralLanguage,
                ItemSummary = $"Defeated ({mode})",
                CombatMode = mode,
                IsBot = IsBot(victim) || IsBot(killerPlayer),
            });
    }

    /// <summary>Emits a vault Zen deposit or withdrawal.</summary>
    /// <param name="player">The player.</param>
    /// <param name="amount">Positive Zen amount moved.</param>
    /// <param name="isDeposit"><c>true</c> for deposit into vault; <c>false</c> for withdrawal from vault.</param>
    public static void EmitVaultZenTransfer(Player player, int amount, bool isDeposit)
    {
        if (amount <= 0)
        {
            return;
        }

        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.VaultZenTransfer,
                ItemSummary = isDeposit ? $"Vault deposit {amount}" : $"Vault withdraw {amount}",
                ZenChange = isDeposit ? -amount : amount,
                Details = isDeposit ? "Deposit" : "Withdraw",
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits an item upgrade (jewel or option modification).</summary>
    /// <param name="player">The upgrading player.</param>
    /// <param name="before">Pre-upgrade snapshot.</param>
    /// <param name="after">Post-upgrade live item.</param>
    /// <param name="handlerName">The upgrade handler type name.</param>
    public static void EmitItemUpgrade(Player player, ActivityItemSnapshot? before, Item after, string handlerName)
    {
        var afterSnap = ActivityItemSnapshot.FromItem(after);
        var beforeList = before is null ? [] : new[] { before };
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.ItemUpgrade,
                ItemSummary = afterSnap.Description,
                OriginSerials = CollectSerials(beforeList, [afterSnap]),
                BeforeItems = beforeList,
                AfterItems = [afterSnap],
                Details = handlerName,
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a market lifecycle event (list, buy, cancel, delivery claim, or proceeds claim).</summary>
    /// <param name="player">The acting player.</param>
    /// <param name="action">Concise action label.</param>
    /// <param name="summary">Concise summary text.</param>
    /// <param name="zenChange">Zen delta if applicable.</param>
    /// <param name="details">Optional non-secret event details.</param>
    public static void EmitMarketEvent(Player player, string action, string summary, long zenChange = 0, string? details = null, Guid? itemSerial = null)
    {
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.MarketEvent,
                ItemSummary = string.IsNullOrWhiteSpace(summary) ? action : summary,
                OriginSerials = itemSerial is { } serial && serial != Guid.Empty ? [serial] : [],
                ZenChange = zenChange,
                Details = string.IsNullOrWhiteSpace(details) ? action : $"{action}; {details}",
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a staff or moderation administrative notice (never containing secrets, tokens, or keys).</summary>
    /// <param name="actor">The staff player issuing the command.</param>
    /// <param name="action">The command or moderation action key.</param>
    /// <param name="targetAccount">Optional target account login name.</param>
    /// <param name="targetCharacter">Optional target character name.</param>
    /// <param name="item">Optional item snapshot (e.g., for <c>/item</c>).</param>
    /// <param name="details">Optional non-secret context.</param>
    public static void EmitAdminNotice(
        Player actor,
        string action,
        string? targetAccount,
        string? targetCharacter,
        ActivityItemSnapshot? item = null,
        string? details = null)
    {
        var items = item is null ? (IReadOnlyList<ActivityItemSnapshot>)[] : [item];
        TryEnqueue(
            actor,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.AdminNotice,
                PartnerAccount = targetAccount,
                PartnerCharacter = targetCharacter,
                ItemSummary = item is not null && !string.IsNullOrWhiteSpace(item.Description) ? $"{action}: {item.Description}" : action,
                OriginSerials = CollectSerials(items),
                AfterItems = items,
                Details = details,
                IsBot = IsBot(actor),
            });
    }

    /// <summary>Emits an anti-cheat or duplicate-item freeze strike.</summary>
    /// <param name="player">The affected player.</param>
    /// <param name="strikeKind">Strike classification label.</param>
    /// <param name="item">Optional item involved (e.g., frozen duplicate).</param>
    /// <param name="details">Optional non-secret diagnostic details.</param>
    public static void EmitAntiCheatStrike(Player player, string strikeKind, Item? item = null, string? details = null)
    {
        var snap = item is null ? null : ActivityItemSnapshot.FromItem(item);
        var items = snap is null ? (IReadOnlyList<ActivityItemSnapshot>)[] : [snap];
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.AntiCheatStrike,
                ItemSummary = snap is not null && !string.IsNullOrWhiteSpace(snap.Description) ? $"{strikeKind}: {snap.Description}" : strikeKind,
                OriginSerials = CollectSerials(items),
                BeforeItems = items,
                Details = details,
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a monster, event, or material loot drop.</summary>
    /// <param name="player">The player receiving drop ownership.</param>
    /// <param name="item">The dropped item.</param>
    /// <param name="monsterNumber">The monster definition number.</param>
    /// <param name="isEventDrop">Whether the drop came from an event drop source.</param>
    public static void EmitLoot(Player player, Item item, short monsterNumber, bool isEventDrop)
    {
        var snap = ActivityItemSnapshot.FromItem(item);
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.Loot,
                ItemSummary = snap.Description,
                OriginSerials = CollectSerials([snap]),
                AfterItems = [snap],
                Details = isEventDrop ? $"EventDrop; Monster={monsterNumber}" : $"Monster={monsterNumber}",
                IsBot = IsBot(player),
            });
    }

    /// <summary>Emits a consumable item usage (distinct from <see cref="ActivityEventKind.ItemUpgrade"/>).</summary>
    /// <param name="player">The player consuming the item.</param>
    /// <param name="before">Pre-consumption snapshot of the consumed item.</param>
    /// <param name="target">Optional target item.</param>
    public static void EmitItemConsumption(Player player, ActivityItemSnapshot before, Item? target)
    {
        var targetList = target is null ? (IReadOnlyList<ActivityItemSnapshot>)[] : [ActivityItemSnapshot.FromItem(target)];
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.ItemConsumption,
                ItemSummary = before.Description,
                OriginSerials = CollectSerials([before], targetList),
                BeforeItems = [before],
                AfterItems = targetList,
                IsBot = IsBot(player),
            });
    }

    /// <summary>Enqueues a persistence save-failure notice without blocking on disk or database I/O inside the save.</summary>
    /// <param name="player">The affected player.</param>
    /// <param name="reason">Concise failure description.</param>
    public static void WriteSaveFailure(Player player, string reason)
    {
        TryEnqueue(
            player,
            new ActivityLogEntry
            {
                Kind = ActivityEventKind.SaveFailure,
                ItemSummary = "Save failure",
                Details = reason,
                IsBot = IsBot(player),
            });
    }

    private static void TryEnqueue(Player player, ActivityLogEntry entry)
    {
        try
        {
            if (player.GameContext.ActivityLog is not { } log)
            {
                return;
            }

            log.Enqueue(entry with
            {
                TimestampUtc = entry.TimestampUtc == default ? player.GameContext.Clock.UtcNow : entry.TimestampUtc,
                Account = string.IsNullOrEmpty(entry.Account) ? (player.Account?.LoginName ?? string.Empty) : entry.Account,
                Character = string.IsNullOrEmpty(entry.Character) ? (player.SelectedCharacter?.Name ?? string.Empty) : entry.Character,
                ServerId = entry.ServerId == 0 ? GetServerId(player.GameContext) : entry.ServerId,
                MapNumber = entry.MapNumber ?? player.CurrentMap?.Definition.Number,
            });
        }
#pragma warning disable CA1031 // Activity logging must never interrupt gameplay.
        catch
#pragma warning restore CA1031
        {
        }
    }

    private static IReadOnlyList<Guid> CollectSerials(params IEnumerable<ActivityItemSnapshot>[] groups)
    {
        HashSet<Guid>? seen = null;
        List<Guid>? result = null;
        foreach (var group in groups)
        {
            foreach (var snap in group)
            {
                if (snap.Serial == Guid.Empty)
                {
                    continue;
                }

                seen ??= [];
                if (seen.Add(snap.Serial))
                {
                    (result ??= []).Add(snap.Serial);
                }
            }
        }

        return result ?? (IReadOnlyList<Guid>)[];
    }

    private static string BuildSummary(IReadOnlyList<ActivityItemSnapshot> before, IReadOnlyList<ActivityItemSnapshot> after, string fallback)
    {
        if (after.Count > 0 && !string.IsNullOrWhiteSpace(after[0].Description))
        {
            return after.Count == 1 ? after[0].Description : $"{after[0].Description} (+{after.Count - 1})";
        }

        if (before.Count > 0 && !string.IsNullOrWhiteSpace(before[0].Description))
        {
            return before.Count == 1 ? before[0].Description : $"{before[0].Description} (+{before.Count - 1})";
        }

        return fallback;
    }

    private static int GetServerId(IGameContext context) => (context as IGameServerContext)?.Id ?? 0;

    private static bool IsBot(Player? player) => player?.Account?.IsBot is true;

    private static Player? ResolveOwningPlayer(ICombatant? combatant)
    {
        var current = combatant;
        for (var depth = 0; depth < 8 && current is not null; depth++)
        {
            if (current is Player player)
            {
                return player;
            }

            if (current is Monster { SummonedBy: { } summoner })
            {
                current = summoner;
                continue;
            }

            current = current.Owner;
        }

        return null;
    }
}
