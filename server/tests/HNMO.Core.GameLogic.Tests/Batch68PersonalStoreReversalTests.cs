// <copyright file="Batch68PersonalStoreReversalTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests Batch #68 Topic 2: real BuyRequestAction rollback restoring open-store slot, price, and exact recorded Zen seller proceeds.</summary>
[TestFixture]
internal sealed class Batch68PersonalStoreReversalTests : ActionTestBase
{
    private const byte StoreSlot = 204;

    /// <summary>When saving fails after payment, the item returns to its original open store slot with its original price and the seller loses exact recorded proceeds even if the fee rate changed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedSaveRestoresOpenStoreItemPriceAndExactRecordedProceedsAsync()
    {
        var (buyer, _, provider) = await this.EnterWithProviderAsync().ConfigureAwait(false);
        try
        {
            this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
            this.Player.SelectedCharacter!.Inventory!.Money = 5_000;
            buyer.SelectedCharacter!.Inventory!.Money = 10_000;

            var item = await this.AddAsync(StoreSlot, storage: this.Player.ShopStorage).ConfigureAwait(false);
            ShopPrice.Set(item, new ShopPrice(1_000));
            this.Player.ShopStorage!.StoreOpen = true;
            await new StoreItemListRequestAction().RequestStoreItemListAsync(buyer, this.Player).ConfigureAwait(false);

            var feePercent = 10;
            ShopPrices.ZenSellerProceedsCalculator = gross =>
            {
                var proceeds = gross - (gross * feePercent / 100);
                feePercent = 50; // Simulate host changing the fee rate before rollback runs.
                return proceeds;
            };
            provider.IsFailing = true;

            await new BuyRequestAction().BuyItemAsync(buyer, this.Player, StoreSlot).ConfigureAwait(false);
            this.World.Logger.Errors.Clear();

            Assert.Multiple(() =>
            {
                Assert.That(this.Player.ShopStorage.StoreOpen, Is.True);
                Assert.That(this.Player.ShopStorage.GetItem(StoreSlot), Is.SameAs(item));
                Assert.That(ShopPrice.Of(item), Is.EqualTo(new ShopPrice(1_000)));
                Assert.That(buyer.Money, Is.EqualTo(10_000));
                Assert.That(this.Player.Money, Is.EqualTo(5_000));
            });
        }
        finally
        {
            provider.IsFailing = false;
            ShopPrices.ZenSellerProceedsCalculator = null;
            await buyer.DisposeAsync().ConfigureAwait(false);
            this.World.Logger.Errors.Clear();
        }
    }
}
