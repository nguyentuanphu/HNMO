// <copyright file="CashShopWaitingPurchasesPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.Persistence;

/// <summary>
/// The step at the start of the game servers which saves the content of earlier purchases, against a real
/// PostgreSQL database.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class CashShopWaitingPurchasesPostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>
    /// Waiting purchases get their content once and keep the message of the sender. They're still what was bought
    /// after the product left the catalog, and an entry without a product stays as it is.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EarlierPurchasesKeepTheirContentAsync()
    {
        var player = await this.LoadAccountAsync("test0").ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var known = player.PersistenceContext.CreateNew<CashShopStorageItem>();
        (known.AccountId, known.ProductSequence, known.PriceSequence, known.AddedAt) = (accountId, 1, 11, DateTime.UtcNow);
        (known.IsGift, known.GiftSenderName, known.GiftMessage) = (true, "Sender", "{\"Kind\":\"text of a player\"}");
        var unknown = player.PersistenceContext.CreateNew<CashShopStorageItem>();
        (unknown.AccountId, unknown.ProductSequence, unknown.PriceSequence, unknown.AddedAt) = (accountId, 9, 99, DateTime.UtcNow);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        using var catalogContext = this.ContextProvider.CreateNewContext(this.Configuration);
        var item = this.Configuration.Items.First(i => i is { Group: 14, Number: 13 });
        var product = catalogContext.CreateNew<CashShopProduct>();
        (product.ProductSequence, product.PriceSequence, product.Price, product.ItemDefinition) = (1, 11, 50, item);
        (product.ItemLevel, product.Quantity, product.Duration) = (0, 3, TimeSpan.FromDays(2));
        var package = catalogContext.CreateNew<CashShopPackage>();
        package.Products.Add(product);
        var catalog = catalogContext.CreateNew<CashShopConfiguration>();
        catalog.Packages.Add(package);
        this.Configuration.CashShopConfiguration = catalog;
        try
        {
            var first = await CashShopWaitingPurchases.SaveContentsAsync(this.ContextProvider, this.Configuration, NullLogger.Instance).ConfigureAwait(false);
            catalog.Packages.Clear();
            var second = await CashShopWaitingPurchases.SaveContentsAsync(this.ContextProvider, this.Configuration, NullLogger.Instance).ConfigureAwait(false);
            Assert.That((first, second), Is.EqualTo((1, 0)));

            using var context = this.ContextProvider.CreateNewTypedContext(typeof(CashShopStorageItem), false, this.Configuration);
            var saved = (await context.GetAsync<CashShopStorageItem>().ConfigureAwait(false)).ToDictionary(i => i.PriceSequence);
            Assert.That(saved, Has.Count.EqualTo(2));
            Assert.That(saved[99].GiftMessage, Is.Null);
            Assert.That(saved[11].AccountId, Is.EqualTo(accountId));
            Assert.That(CashShopBoughtProduct.GetGiftMessage(saved[11]), Is.EqualTo("{\"Kind\":\"text of a player\"}"));
            var bought = CashShopBoughtProduct.GetProduct(saved[11], this.Configuration);
            Assert.That(bought?.ItemDefinition, Is.SameAs(item));
            Assert.That((bought!.Quantity, bought.Duration, bought.Price), Is.EqualTo((3, TimeSpan.FromDays(2), 50)));
        }
        finally
        {
            this.Configuration.CashShopConfiguration = null;
        }
    }
}
