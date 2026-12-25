// <copyright file="SeasonNineMarketShopsPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Verifies buying one item from each of the two Season 9 Loren Market shop kinds (12-item merchant 683 and
/// 32-item merchant 686) persists both items and the remaining Zen in PostgreSQL.
/// Set <c>HNMO_TEST_POSTGRES</c> to run against PostgreSQL.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class SeasonNineMarketShopsPostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>Buys one item from merchant 683 and one from merchant 686, saves, and reloads from PostgreSQL.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyOneItemFromEachLorenMarketShopKindAndReloadFromPostgresAsync()
    {
        using (var updateContext = this.ContextProvider.CreateNewContext())
        {
            var config = (await updateContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(updateContext, config).ConfigureAwait(false);
            await new SeasonNineMarketShopsUpdatePlugIn(() => true).ApplyUpdateAsync(updateContext, config).ConfigureAwait(false);
            Assert.That(await updateContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        // Apply to this.Configuration in memory as well so LoadAsync("test1")'s GameContext has the updated definitions.
        using (var memContext = this.ContextProvider.CreateNewContext())
        {
            await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(memContext, this.Configuration).ConfigureAwait(false);
            await new SeasonNineMarketShopsUpdatePlugIn(() => true).ApplyUpdateAsync(memContext, this.Configuration).ConfigureAwait(false);
        }

        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        player.Money = 500_000;
        var initialMoney = player.Money;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var buyAction = new BuyNpcItemAction();
        var priceCalculator = new ItemPriceCalculator();

        var marceDef = this.Configuration.Monsters.Single(m => m.Number == 683);
        var marceItem = marceDef.MerchantStore!.Items.Single(i => i.ItemSlot == 0);
        var marcePrice = Math.Max(0, priceCalculator.CalculateFinalBuyingPrice(marceItem));
        var marceSpawn = new MonsterSpawnArea { MonsterDefinition = marceDef, X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y, Quantity = 1 };
        player.OpenedNpc = new NonPlayerCharacter(marceSpawn, marceDef, player.CurrentMap!);
        await buyAction.BuyItemAsync(player, 0).ConfigureAwait(false);

        var sophiaDef = this.Configuration.Monsters.Single(m => m.Number == 686);
        var sophiaItem = sophiaDef.MerchantStore!.Items.Single(i => i.ItemSlot == 0);
        var sophiaPrice = Math.Max(0, priceCalculator.CalculateFinalBuyingPrice(sophiaItem));
        var sophiaSpawn = new MonsterSpawnArea { MonsterDefinition = sophiaDef, X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y, Quantity = 1 };
        player.OpenedNpc = new NonPlayerCharacter(sophiaSpawn, sophiaDef, player.CurrentMap!);
        await buyAction.BuyItemAsync(player, 0).ConfigureAwait(false);

        player.OpenedNpc = null;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var expectedMoney = initialMoney - marcePrice - sophiaPrice;
        var reloaded = await this.LoadAccountAsync("test1").ConfigureAwait(false);
        await reloaded.SetSelectedCharacterAsync(reloaded.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.SelectedCharacter!.Inventory!.Money, Is.EqualTo(expectedMoney));
            Assert.That(
                reloaded.SelectedCharacter.Inventory.Items.Any(i => i.Definition?.Group == marceItem.Definition!.Group && i.Definition?.Number == marceItem.Definition.Number),
                Is.True,
                "Purchased item from 12-item shop (683) must persist in PostgreSQL.");
            Assert.That(
                reloaded.SelectedCharacter.Inventory.Items.Any(i => i.Definition?.Group == sophiaItem.Definition!.Group && i.Definition?.Number == sophiaItem.Definition.Number),
                Is.True,
                "Purchased item from 32-item shop (686) must persist in PostgreSQL.");
        });
    }
}
