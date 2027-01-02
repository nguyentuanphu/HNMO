// <copyright file="ItemCraftAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using Microsoft.Extensions.Logging;

/// <summary>Combines the items which a player has put into the window of an NPC.</summary>
public class ItemCraftAction
{
    private static readonly Dictionary<string, Func<SimpleCraftingSettings, IItemCraftingHandler>> HandlersWithSettings = new()
    {
        [typeof(SimpleItemCraftingHandler).FullName!] = x => new SimpleItemCraftingHandler(x),
        [typeof(ChaosCardCrafting).FullName!] = x => new ChaosCardCrafting(x),
        [typeof(ChaosWeaponAndFirstWingsCrafting).FullName!] = x => new ChaosWeaponAndFirstWingsCrafting(x),
        [typeof(DarkHorseCrafting).FullName!] = x => new DarkHorseCrafting(x),
        [typeof(DinorantCrafting).FullName!] = x => new DinorantCrafting(x),
        [typeof(GuardianOptionCrafting).FullName!] = x => new GuardianOptionCrafting(x),
        [typeof(LordsMixCrafting).FullName!] = x => new LordsMixCrafting(x),
        [typeof(LuckyItemRefiningCrafting).FullName!] = x => new LuckyItemRefiningCrafting(x),
        [typeof(LuckyItemTicketExchangeCrafting).FullName!] = x => new LuckyItemTicketExchangeCrafting(x),
        [typeof(MountSeedSphereCrafting).FullName!] = x => new MountSeedSphereCrafting(x),
        [typeof(RefineStoneCrafting).FullName!] = x => new RefineStoneCrafting(x),
        [typeof(RemoveSeedSphereCrafting).FullName!] = x => new RemoveSeedSphereCrafting(x),
        [typeof(RestoreItemCrafting).FullName!] = x => new RestoreItemCrafting(x),
        [typeof(SecondWingsCrafting).FullName!] = x => new SecondWingsCrafting(x),
        [typeof(SeedSphereCrafting).FullName!] = x => new SeedSphereCrafting(x),
        [typeof(SocketWeaponCrafting).FullName!] = x => new SocketWeaponCrafting(x),
        [typeof(ThirdWingsCrafting).FullName!] = x => new ThirdWingsCrafting(x),
    };

    private static readonly Dictionary<string, Func<IItemCraftingHandler>> HandlersWithoutSettings = new()
    {
        [typeof(BloodCastleTicketCrafting).FullName!] = () => new BloodCastleTicketCrafting(),
        [typeof(DevilSquareTicketCrafting).FullName!] = () => new DevilSquareTicketCrafting(),
        [typeof(FenrirUpgradeCrafting).FullName!] = () => new FenrirUpgradeCrafting(),
        [typeof(FenrirUpgradeCraftingGold).FullName!] = () => new FenrirUpgradeCraftingGold(),
        [typeof(IllusionTempleTicketCrafting).FullName!] = () => new IllusionTempleTicketCrafting(),
    };

    /// <summary>Makes the handler of a recipe.</summary>
    /// <param name="typeName">The full name of its class.</param>
    /// <param name="settings">The settings of the recipe, if there are any.</param>
    /// <returns>The handler; <c>null</c> if there is no such class, or if it lacks its settings.</returns>
    public static IItemCraftingHandler? Create(string typeName, SimpleCraftingSettings? settings)
        => string.IsNullOrWhiteSpace(typeName) ? (settings is not null ? new SimpleItemCraftingHandler(settings) : null)
            : HandlersWithoutSettings.TryGetValue(typeName, out var create) ? create()
            : settings is not null && HandlersWithSettings.TryGetValue(typeName, out var createWithSettings) ? createWithSettings(settings)
            : null;

    /// <summary>Combines the items. Without the open window of such an NPC nothing happens.</summary>
    /// <param name="player">The player.</param>
    /// <param name="mixTypeId">The number of the recipe.</param>
    /// <param name="socketSlot">The socket, from 0 on, if the recipe works on one.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// The spec only names the window of the Chaos Machine, but other NPCs have recipes too, so every window for items counts. Unconfirmed:
    /// a recipe which the NPC or the realm doesn't have is answered like wrong items, and items which stay are shown again.
    /// </remarks>
    public ValueTask MixItemsAsync(Player player, byte mixTypeId, byte socketSlot) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var restrictions = player.GameContext.Restrictions;
        if (player.IsLeaving || !player.IsAlive || player.GetStorage(Storages.ChaosMachine) is not { } window || player.OpenedNpc is not { } npc
            || await restrictions.RefuseInRealmAsync(player, RestrictedAction.Craft).ConfigureAwait(false)
            || await restrictions.RefuseLockedAsync(player, RestrictedAction.Craft, null).ConfigureAwait(false))
        {
            return;
        }

        if (player.IsLeaving || !player.IsAlive || player.GetStorage(Storages.ChaosMachine) != window || player.OpenedNpc != npc)
        {
            return;
        }

        if (window.Items.Any(x => AntiDupe.DuplicateItemDetector.IsItemFrozen(player, x)))
        {
            player.ShowMessage(() => player.GetText(AntiDupe.DuplicateItemDetector.FrozenMessageEn, AntiDupe.DuplicateItemDetector.FrozenMessageVi));
            player.Show<IShowItemCraftingResultPlugIn>(x => x.ShowResultAsync(CraftingResult.IncorrectMixItems, null));
            return;
        }

        if (GetCraftings(player).FirstOrDefault(x => x.Number == mixTypeId) is not { } crafting || CreateHandler(player, crafting) is not { } handler)
        {
            player.Show<IShowItemCraftingResultPlugIn>(x => x.ShowResultAsync(CraftingResult.IncorrectMixItems, null));
            return;
        }

        var beforeMix = ActivityLogEmitter.SnapshotMany(window.Items);
        CraftingResult result;
        Item? item;
        try
        {
            (result, item) = await handler.DoMixAsync(player, socketSlot).ConfigureAwait(false);
        }
        finally
        {
            // Otherwise whoever leaves now would get back what was used up.
            player.TrySyncMixBackup(npc);
        }

        if (result is not (CraftingResult.Success or CraftingResult.Failed))
        {
            player.Show<IShowItemCraftingResultPlugIn>(x => x.ShowResultAsync(result, item));
            return;
        }

        // Save before confirming success/failure, updating client views, announcing, or firing post-craft hooks.
        var saved = await player.SaveProgressAfterMixAsync().ConfigureAwait(false);
        if (!saved)
        {
            player.ShowMessage(() => player.GetText(
                "Could not save your crafting result. Please relog before continuing.",
                "Không thể lưu kết quả ép đồ. Vui lòng đăng nhập lại trước khi tiếp tục."));
            return;
        }

        player.Show<IShowItemCraftingResultPlugIn>(x => x.ShowResultAsync(result, item));
        ActivityLogEmitter.EmitCraftingMix(player, mixTypeId, result, beforeMix, item);

        var content = window.Items.ToList();
        if (content.Exists(x => x != item))
        {
            player.Show<IShowMerchantStoreItemListPlugIn>(x => x.ShowMerchantStoreItemListAsync(content, StoreKind.ChaosMachine));
        }

        player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        if (result == CraftingResult.Success && item is not null)
        {
            await player.GameContext.RateTuning.AnnounceCraftingAsync(player, item).ConfigureAwait(false);
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemCraftedPlugIn>() is { } plugIn)
        {
            await player.RunLoggedAsync(() => plugIn.ItemCraftedAsync(player, result)).ConfigureAwait(false);
        }
    });

    /// <summary>Finds the recipe which fits the items in the window.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The first one; <c>null</c> if there is none.</returns>
    public ItemCrafting? FindAppropriateCraftingByItems(Player player) => Find(player)?.Crafting;

    /// <summary>Shows what combining the items in the window would cost and how good the chance is.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask ShowCraftingPreviewAsync(Player player) => player.RunPersistenceExclusiveAsync(() =>
    {
        if (player.GetStorage(Storages.ChaosMachine) is not null)
        {
            var found = Find(player);
            player.Show<IShowItemCraftingPreviewPlugIn>(x => x.ShowCraftingPreviewAsync(found?.Crafting, found?.SuccessRate ?? 0, found?.Price ?? 0));
        }

        return default;
    });

    private static (ItemCrafting Crafting, byte SuccessRate, int Price)? Find(Player player)
    {
        foreach (var crafting in GetCraftings(player))
        {
            if (CreateHandler(player, crafting) is BaseItemCraftingHandler handler && handler.GetRequiredItemsAndPrice(player) is { Error: null } found)
            {
                var adjustedRate = PlugIns.GameplayRules.ChaosRatesPlugIn.AdjustSuccessRate(player, crafting.Number, found.SuccessRate);
                var effectiveRate = (byte)Math.Clamp(player.GameContext.RateTuning.GetEffectiveCraftingRate(player, crafting.Number, adjustedRate), 0, 100);
                return (crafting, effectiveRate, found.Price);
            }
        }

        return null;
    }

    private static IEnumerable<ItemCrafting> GetCraftings(Player player)
        => player.OpenedNpc?.Definition.ItemCraftings.Where(x => player.GameContext.Restrictions.IsCraftingAllowed(player.GameContext.Realm, x)) ?? [];

    private static IItemCraftingHandler? CreateHandler(Player player, ItemCrafting crafting)
    {
        var result = Create(crafting.ItemCraftingHandlerClassName, crafting.SimpleCraftingSettings);
        if (result is null)
        {
            player.Logger.LogWarning("The recipe {Number} has no usable handler.", crafting.Number);
        }
        else if (result is BaseItemCraftingHandler handler)
        {
            handler.CraftingNumber = crafting.Number;
        }

        return result;
    }
}
