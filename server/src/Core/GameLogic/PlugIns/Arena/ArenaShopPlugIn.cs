// <copyright file="ArenaShopPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Arena Honor Points shop (active on home realms only, disabled inside Arena realm).</summary>
[Guid("2B6F9D41-7E83-4C25-A9D0-5F1C8E3B6A72")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ArenaShopPlugIn_Name), Description = nameof(PlugInResources.ArenaShopPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ArenaShopPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ArenaShopConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public ArenaShopConfiguration? Configuration { get; set; }

    /// <summary>Returns the shop configuration when on a home realm, or <c>null</c> inside the Arena realm.</summary>
    public ArenaShopConfiguration? StateOf(IGameContext context)
        => context.Realm == RealmKind.Arena ? null : (this.Configuration ?? new ArenaShopConfiguration());

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ArenaShopConfiguration();

    /// <summary>Buys an Arena shop item using <paramref name="rankingStore"/> with automatic refund on failure.</summary>
    public ValueTask<(bool Ok, string Error)> BuyWithStoreAsync(
        Player player,
        string itemKey,
        HNMO.GameLogic.Arena.ArenaRankingStore rankingStore)
    {
        ArgumentNullException.ThrowIfNull(rankingStore);
        return this.BuyAsync(
            player,
            itemKey,
            (login, price) => rankingStore.TrySpendPoints(login, price, $"arena_shop:{itemKey}", player.GameContext.Clock.UtcNow),
            (login, price) => rankingStore.RefundPoints(login, price, $"arena_shop_refund:{itemKey}", player.GameContext.Clock.UtcNow));
    }

    /// <summary>Buys an Arena shop item using <paramref name="trySpendPoints"/> and refunds on inventory failure.</summary>
    public async ValueTask<(bool Ok, string Error)> BuyAsync(
        Player player,
        string itemKey,
        Func<string, int, bool> trySpendPoints,
        Action<string, int>? refundPoints = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(trySpendPoints);

        if (this.StateOf(player.GameContext) is not { } cfg || player.Account is not { } account || player.Inventory is null)
        {
            return (false, "disabled");
        }

        var shopItem = cfg.Items.FirstOrDefault(i => string.Equals(i.Key, itemKey, StringComparison.OrdinalIgnoreCase));
        if (shopItem is null)
        {
            return (false, "unknownItem");
        }

        var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == shopItem.Group && i.Number == shopItem.Number);
        if (def is null)
        {
            return (false, "missingDefinition");
        }

        if (!trySpendPoints(account.LoginName, shopItem.PricePoints))
        {
            return (false, "notEnoughPoints");
        }

        var created = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        created.Definition = def;
        created.Durability = Math.Max((byte)1, def.Durability);
        if (!await player.Inventory.AddItemAsync(created).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            refundPoints?.Invoke(account.LoginName, shopItem.PricePoints);
            return (false, "noSpace");
        }

        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            await player.Inventory.RemoveItemAsync(created).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            refundPoints?.Invoke(account.LoginName, shopItem.PricePoints);
            return (false, "saveFailed");
        }

        await player.InvokeViewPlugInAsync<HNMO.GameLogic.Views.Inventory.IItemAppearPlugIn>(v => v.ItemAppearAsync(created)).ConfigureAwait(false);
        return (true, string.Empty);
    }
}
