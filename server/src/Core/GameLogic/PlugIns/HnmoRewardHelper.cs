// <copyright file="HnmoRewardHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Outcome of attempting an idempotent unique-reference coin grant.</summary>
internal enum CoinGrantOutcome
{
    /// <summary>The coin grant was created and applied successfully.</summary>
    Granted,

    /// <summary>A grant with the same unique reference already existed.</summary>
    AlreadyGranted,

    /// <summary>Persisting the grant failed or the player cannot receive coins.</summary>
    Failed,
}

/// <summary>Detailed outcome of attempting to grant a reward bundle of Zen, coins, and items.</summary>
internal enum RewardGrantOutcome
{
    /// <summary>Every component was granted and persisted.</summary>
    Granted,

    /// <summary>The bundle configuration or item definitions were invalid.</summary>
    InvalidConfig,

    /// <summary>The recipient inventory did not have enough space for all items together.</summary>
    InventoryFull,

    /// <summary>Adding the Zen reward would exceed the configured inventory Zen limit.</summary>
    ZenLimit,

    /// <summary>Adding the coin reward would overflow the account coin balance.</summary>
    CoinLimit,

    /// <summary>A coin grant with the same unique reference already existed.</summary>
    CoinAlreadyGranted,

    /// <summary>The recipient cannot receive coins (missing account, saves disabled, or invalid currency).</summary>
    CannotReceiveCoins,

    /// <summary>Saving failed cleanly and all in-memory mutations were rolled back.</summary>
    SaveFailed,

    /// <summary>Saving returned an unknown outcome; state may already have been persisted.</summary>
    SaveUnknown,

    /// <summary>Items and/or Zen were delivered while the shop/coin minting is off; coins remain waiting alone.</summary>
    GoodsGrantedCoinsWaiting,
}

/// <summary>Shared helpers for granting HNMO Zen, coin grants (unique-reference), and item rewards plus time zone resolution.</summary>
internal static class HnmoRewardHelper
{
    /// <summary>Resolves a configured time zone id safely, falling back to UTC.</summary>
    /// <param name="timeZoneId">Configured Windows or IANA time zone identifier.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    /// <summary>Converts a UTC instant to local date in <paramref name="timeZoneId"/>.</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZoneId">The configured time zone identifier.</param>
    /// <returns>The local calendar date.</returns>
    public static DateOnly GetLocalDate(DateTime utcNow, string? timeZoneId)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), ResolveTimeZone(timeZoneId)));

    /// <summary>Checks for <paramref name="grantRef"/> using an indexed lookup across pending and historical grants.</summary>
    /// <param name="player">The player.</param>
    /// <param name="accountId">The account id.</param>
    /// <param name="grantRef">The grant reference string.</param>
    /// <returns><c>true</c> if any matching pending or historical grant exists.</returns>
    public static async ValueTask<bool> HasCoinGrantReferenceAsync(Player player, Guid accountId, string grantRef)
        => !string.IsNullOrWhiteSpace(grantRef)
            && await player.PersistenceContext.HasCashShopCoinGrantAsync(accountId, grantRef).ConfigureAwait(false);

    /// <summary>Writes a unique-reference <see cref="CashShopCoinGrant"/> and applies it via normal coin save, distinguishing duplicate references from failures.</summary>
    /// <param name="player">The player.</param>
    /// <param name="coinType">The currency type.</param>
    /// <param name="amount">The positive coin amount.</param>
    /// <param name="reference">Unique idempotent grant reference.</param>
    /// <param name="reason">Human-readable grant reason stored on the grant.</param>
    /// <returns>The <see cref="CoinGrantOutcome"/>.</returns>
    public static async ValueTask<CoinGrantOutcome> TryGrantCoinsDetailedAsync(
        Player player,
        CashShopCoinType coinType,
        int amount,
        string? reference = null,
        string? reason = null)
    {
        if (amount <= 0)
        {
            return CoinGrantOutcome.Granted;
        }

        if (player.Account is not { } account || player.SavesDisabled || !Enum.IsDefined(coinType))
        {
            return CoinGrantOutcome.Failed;
        }

        var accountId = account.GetAccountId();
        var grantRef = string.IsNullOrWhiteSpace(reference) ? Guid.NewGuid().ToString("N") : reference.Trim();
        var outcome = CoinGrantOutcome.Failed;

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (await HasCoinGrantReferenceAsync(player, accountId, grantRef).ConfigureAwait(false))
            {
                outcome = CoinGrantOutcome.AlreadyGranted;
                return;
            }

            var grant = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            grant.AccountId = accountId;
            grant.CoinType = coinType;
            grant.Amount = amount;
            grant.Reason = reason ?? "Reward";
            grant.GrantedBy = "HNMO";
            grant.Reference = grantRef;
            grant.CreatedAt = player.GameContext.Clock.UtcNow;

            await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
            if (player.SavesDisabled || grant.AppliedAt is null)
            {
                var mintingLocked = CashShopFeaturePlugIn.GetSettings(player.GameContext)?.CoinMintingLocked is true;
                if (!player.SavesDisabled && !mintingLocked)
                {
                    await player.PersistenceContext.DeleteAsync(grant).ConfigureAwait(false);
                }

                outcome = CoinGrantOutcome.Failed;
                return;
            }

            outcome = CoinGrantOutcome.Granted;
            ActivityLogEmitter.EmitGrant(player, 0, amount, coinType, [], reason);
        }).ConfigureAwait(false);

        return outcome;
    }

    /// <summary>Writes a unique-reference <see cref="CashShopCoinGrant"/> and applies it via normal coin save.</summary>
    /// <param name="player">The player.</param>
    /// <param name="coinType">The currency type.</param>
    /// <param name="amount">The positive coin amount.</param>
    /// <param name="reference">Unique idempotent grant reference.</param>
    /// <param name="reason">Human-readable grant reason stored on the grant.</param>
    /// <returns><c>true</c> if coins were newly granted (or amount &lt;= 0); <c>false</c> if duplicate, save failed, or ineligible.</returns>
    public static async ValueTask<bool> TryGrantCoinsAsync(
        Player player,
        CashShopCoinType coinType,
        int amount,
        string? reference = null,
        string? reason = null)
        => await TryGrantCoinsDetailedAsync(player, coinType, amount, reference, reason).ConfigureAwait(false) == CoinGrantOutcome.Granted;

    /// <summary>Checks whether all configured items exist, fit together in the bag, Zen fits, and coin preconditions hold without mutating state.</summary>
    /// <param name="player">The target player.</param>
    /// <param name="zen">Zen amount.</param>
    /// <param name="coins">Coin amount.</param>
    /// <param name="coinType">Currency type.</param>
    /// <param name="items">Configured item rewards.</param>
    /// <param name="coinReference">Optional unique coin grant reference.</param>
    /// <returns><c>true</c> if the reward bundle can be granted cleanly.</returns>
    public static async ValueTask<bool> CanGrantRewardsAsync(
        Player player,
        int zen,
        int coins,
        CashShopCoinType coinType,
        IEnumerable<HnmoRewardItemConfig>? items,
        string? coinReference = null)
    {
        var (failure, _) = await ValidateBundleAsync(player, zen, coins, coinType, items, coinReference).ConfigureAwait(false);
        return failure == RewardGrantOutcome.Granted;
    }

    /// <summary>Grants Zen, unique-reference coin grants, and items atomically (all-or-nothing).</summary>
    /// <param name="player">The player.</param>
    /// <param name="zen">Zen amount to add.</param>
    /// <param name="coins">Coin amount to add.</param>
    /// <param name="coinType">Currency type.</param>
    /// <param name="items">Configured item rewards.</param>
    /// <param name="coinReference">Optional unique reference for the coin grant.</param>
    /// <param name="coinReason">Optional reason stored on the coin grant.</param>
    /// <returns><c>true</c> when every item, Zen, and coin reward was persisted; <c>false</c> otherwise with full rollback.</returns>
    public static async ValueTask<bool> TryGrantRewardsAsync(
        Player player,
        int zen,
        int coins,
        CashShopCoinType coinType,
        IEnumerable<HnmoRewardItemConfig>? items,
        string? coinReference = null,
        string? coinReason = null)
        => await TryGrantRewardsDetailedAsync(player, zen, coins, coinType, items, coinReference, coinReason).ConfigureAwait(false) == RewardGrantOutcome.Granted;

    /// <summary>Grants Zen, unique-reference coin grants, and items atomically, returning the specific failure reason when rejected.</summary>
    /// <param name="player">The player.</param>
    /// <param name="zen">Zen amount to add.</param>
    /// <param name="coins">Coin amount to add.</param>
    /// <param name="coinType">Currency type.</param>
    /// <param name="items">Configured item rewards.</param>
    /// <param name="coinReference">Optional unique reference for the coin grant.</param>
    /// <param name="coinReason">Optional reason stored on the coin grant.</param>
    /// <returns>The detailed <see cref="RewardGrantOutcome"/>.</returns>
    public static ValueTask<RewardGrantOutcome> TryGrantRewardsDetailedAsync(
        Player player,
        int zen,
        int coins,
        CashShopCoinType coinType,
        IEnumerable<HnmoRewardItemConfig>? items,
        string? coinReference = null,
        string? coinReason = null)
        => player.RunPersistenceExclusiveAsync(async () =>
        {
            var (validationOutcome, builtItems) = await ValidateBundleAsync(player, zen, coins, coinType, items, coinReference).ConfigureAwait(false);
            if (validationOutcome != RewardGrantOutcome.Granted)
            {
                return validationOutcome;
            }

            if (builtItems.Count == 0 && zen == 0 && coins == 0)
            {
                return RewardGrantOutcome.Granted;
            }

            var addedItems = new List<Item>();
            if (builtItems.Count > 0)
            {
                if (player.Inventory is not { } inventory)
                {
                    return RewardGrantOutcome.InventoryFull;
                }

                foreach (var built in builtItems)
                {
                    var stored = player.CreateStoredItem(built);
                    if (!await inventory.AddItemAsync(stored).ConfigureAwait(false))
                    {
                        await player.PersistenceContext.DeleteAsync(stored).ConfigureAwait(false);
                        await RollbackAddedItemsAsync(player, inventory, addedItems).ConfigureAwait(false);
                        return RewardGrantOutcome.InventoryFull;
                    }

                    addedItems.Add(stored);
                }
            }

            var addedZen = false;
            if (zen > 0)
            {
                if (!player.TryAddMoney(zen))
                {
                    if (player.Inventory is { } inv)
                    {
                        await RollbackAddedItemsAsync(player, inv, addedItems).ConfigureAwait(false);
                    }

                    return RewardGrantOutcome.ZenLimit;
                }

                addedZen = true;
            }

            CashShopCoinGrant? grant = null;
            var coinsWaitingShopOff = coins > 0 && CashShopFeaturePlugIn.GetSettings(player.GameContext)?.CoinMintingLocked is true;
            if (coins > 0 && !coinsWaitingShopOff)
            {
                var account = player.Account!;
                var grantRef = string.IsNullOrWhiteSpace(coinReference) ? Guid.NewGuid().ToString("N") : coinReference.Trim();
                grant = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
                grant.AccountId = account.GetAccountId();
                grant.CoinType = coinType;
                grant.Amount = coins;
                grant.Reason = coinReason ?? "Reward";
                grant.GrantedBy = "HNMO";
                grant.Reference = grantRef;
                grant.CreatedAt = player.GameContext.Clock.UtcNow;

                await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
                if (player.SavesDisabled || grant.AppliedAt is null)
                {
                    if (!player.SavesDisabled)
                    {
                        await player.PersistenceContext.DeleteAsync(grant).ConfigureAwait(false);
                        if (addedZen)
                        {
                            player.TryRemoveMoney(zen);
                        }

                        if (player.Inventory is { } inv)
                        {
                            await RollbackAddedItemsAsync(player, inv, addedItems).ConfigureAwait(false);
                        }

                        return RewardGrantOutcome.SaveFailed;
                    }

                    return RewardGrantOutcome.SaveUnknown;
                }
            }
            else if (addedItems.Count > 0 || addedZen)
            {
                var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
                if (saved is not true)
                {
                    if (saved is false)
                    {
                        if (addedZen)
                        {
                            player.TryRemoveMoney(zen);
                        }

                        if (player.Inventory is { } inv)
                        {
                            await RollbackAddedItemsAsync(player, inv, addedItems).ConfigureAwait(false);
                        }

                        return RewardGrantOutcome.SaveFailed;
                    }

                    return RewardGrantOutcome.SaveUnknown;
                }
            }

            foreach (var stored in addedItems)
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(stored));
                ItemExpirySender.QueueItemExpiry(player, stored);
            }

            if (coinsWaitingShopOff)
            {
                if (addedItems.Count > 0 || addedZen)
                {
                    ActivityLogEmitter.EmitGrant(player, zen, 0, coinType, ActivityLogEmitter.SnapshotMany(addedItems), coinReason);
                }

                return RewardGrantOutcome.GoodsGrantedCoinsWaiting;
            }

            ActivityLogEmitter.EmitGrant(player, zen, coins, coinType, ActivityLogEmitter.SnapshotMany(addedItems), coinReason);
            return RewardGrantOutcome.Granted;
        });

    /// <summary>Converts a <see cref="CashShopCoinType"/> to client protocol name.</summary>
    /// <param name="coinType">The coin type.</param>
    /// <returns>Protocol string.</returns>
    public static string ToCoinTypeName(CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => "WCoinC",
        CashShopCoinType.WCoinP => "WCoinP",
        _ => "GoblinPoints",
    };

    private static async ValueTask<(RewardGrantOutcome Outcome, List<TemporaryItem> BuiltItems)> ValidateBundleAsync(
        Player player,
        int zen,
        int coins,
        CashShopCoinType coinType,
        IEnumerable<HnmoRewardItemConfig>? items,
        string? coinReference)
    {
        var builtItems = new List<TemporaryItem>();
        if (zen < 0 || coins < 0)
        {
            return (RewardGrantOutcome.InvalidConfig, builtItems);
        }

        if (zen > 0)
        {
            var maxZen = player.GameContext.Configuration.MaximumInventoryMoney > 0
                ? player.GameContext.Configuration.MaximumInventoryMoney
                : int.MaxValue;
            if ((long)player.Money + zen > maxZen)
            {
                return (RewardGrantOutcome.ZenLimit, builtItems);
            }
        }

        if (coins > 0)
        {
            if (player.Account is not { } account || player.SavesDisabled || !Enum.IsDefined(coinType))
            {
                return (RewardGrantOutcome.CannotReceiveCoins, builtItems);
            }

            if ((long)account.GetCoins(coinType) + coins > int.MaxValue)
            {
                return (RewardGrantOutcome.CoinLimit, builtItems);
            }

            if (!string.IsNullOrWhiteSpace(coinReference)
                && await HasCoinGrantReferenceAsync(player, account.GetAccountId(), coinReference.Trim()).ConfigureAwait(false))
            {
                return (RewardGrantOutcome.CoinAlreadyGranted, builtItems);
            }
        }

        var itemList = items?.Where(i => i.Count > 0).ToList() ?? [];
        foreach (var entry in itemList)
        {
            if (entry.Number < 0)
            {
                return (RewardGrantOutcome.InvalidConfig, builtItems);
            }

            var spec = new ItemSpecification(
                entry.Group,
                entry.Number,
                entry.Level,
                entry.Skill,
                entry.Luck,
                entry.OptionLevel,
                (byte)Math.Clamp(entry.ExcellentOptions, 0, byte.MaxValue));
            if (GameMasterItemFactory.FindDefinition(player.GameContext, spec) is not { } definition)
            {
                return (RewardGrantOutcome.InvalidConfig, builtItems);
            }

            var sample = GameMasterItemFactory.CreateNewItem(player.GameContext, definition, spec);
            if (sample.IsStackable())
            {
                var maxStack = definition.Durability > 0 ? definition.Durability : byte.MaxValue;
                var remaining = entry.Count;
                while (remaining > 0)
                {
                    var stackItem = GameMasterItemFactory.CreateNewItem(player.GameContext, definition, spec);
                    var chunk = (byte)Math.Min(remaining, maxStack);
                    stackItem.Durability = chunk;
                    builtItems.Add(stackItem);
                    remaining -= chunk;
                }
            }
            else
            {
                for (var i = 0; i < entry.Count; i++)
                {
                    var piece = GameMasterItemFactory.CreateNewItem(player.GameContext, definition, spec);
                    if (entry.Durability > 0)
                    {
                        piece.Durability = entry.Durability;
                    }

                    builtItems.Add(piece);
                }
            }
        }

        if (builtItems.Count > 0)
        {
            if (player.Inventory is not { } inventory)
            {
                return (RewardGrantOutcome.InventoryFull, builtItems);
            }

            if (!await AllItemsFitTogetherAsync(inventory, builtItems).ConfigureAwait(false))
            {
                return (RewardGrantOutcome.InventoryFull, builtItems);
            }
        }

        return (RewardGrantOutcome.Granted, builtItems);
    }

    private static async ValueTask<bool> AllItemsFitTogetherAsync(IInventoryStorage inventory, IReadOnlyList<TemporaryItem> builtItems)
    {
        var probeStorage = new Model.ItemStorage();
        var bagExtensionCount = inventory.Extensions.Count(e => !e.ContainsSlot(EquipmentSlots.PentagramSlot));
        var probeInventory = new InventoryStorage(probeStorage, bagExtensionCount);

        var occupied = inventory.Items
            .Concat(inventory.Extensions.Where(e => !e.ContainsSlot(EquipmentSlots.PentagramSlot)).SelectMany(e => e.Items))
            .Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount);

        foreach (var existing in occupied)
        {
            var clone = new Model.Item
            {
                Id = Guid.NewGuid(),
                ItemSlot = existing.ItemSlot,
                Durability = existing.Durability,
                Definition = existing.Definition is { } d
                    ? new Model.ItemDefinition { Width = Math.Max((byte)1, d.Width), Height = Math.Max((byte)1, d.Height), Durability = d.Durability }
                    : new Model.ItemDefinition { Width = 1, Height = 1, Durability = 1 },
            };
            await probeInventory.AddItemAsync(existing.ItemSlot, clone).ConfigureAwait(false);
        }

        foreach (var built in builtItems)
        {
            var def = built.Definition!;
            var piece = new Model.Item
            {
                Id = Guid.NewGuid(),
                Durability = built.Durability,
                Definition = new Model.ItemDefinition { Width = Math.Max((byte)1, def.Width), Height = Math.Max((byte)1, def.Height), Durability = def.Durability },
            };
            if (!await probeInventory.AddItemAsync(piece).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    private static async ValueTask RollbackAddedItemsAsync(Player player, IInventoryStorage inventory, IReadOnlyList<Item> addedItems)
    {
        for (var i = addedItems.Count - 1; i >= 0; i--)
        {
            var item = addedItems[i];
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }
    }
}
