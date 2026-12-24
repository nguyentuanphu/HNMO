// <copyright file="CashShopCoinTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.Reflection;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for granted coins and for the ids of the plug-ins.</summary>
[TestFixture]
internal class CashShopCoinTests : CashShopTestBase
{
    /// <summary>COIN-01.</summary>
    /// <param name="current">The coins before.</param>
    /// <param name="delta">The change.</param>
    /// <param name="isApplied">Whether it's possible.</param>
    /// <param name="balance">The coins afterwards.</param>
    /// <param name="applied">What has changed.</param>
    [TestCase(500, 250, true, 750, 250)]
    [TestCase(120, -500, true, 0, -120)]
    [TestCase(2147483600, 100, false, 2147483600, 0)]
    [TestCase(2147483600, 47, true, 2147483647, 47)]
    public async Task GrantAsync(int current, int delta, bool isApplied, int balance, int applied)
    {
        foreach (var coinType in Enum.GetValues<CashShopCoinType>())
        {
            var account = new Model.Account { WCoinC = current, WCoinP = current, GoblinPoints = current };
            Assert.That(account.TryChangeCoins(coinType, delta, out var change), Is.EqualTo(isApplied));
            Assert.That((account.GetCoins(coinType), change), Is.EqualTo((balance, applied)));
            Assert.That(account.WCoinC + (long)account.WCoinP + account.GoblinPoints, Is.EqualTo((2L * current) + balance));
        }

        // The same with a grant which waits for the login.
        var (player, _) = await this.World.LogInAsync().ConfigureAwait(false);
        await using (player.ConfigureAwait(false))
        {
            player.Account!.WCoinP = current;
            var character = this.World.Character();
            player.Account.Characters.Add(character);
            var grant = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            (grant.AccountId, grant.CoinType, grant.Amount, grant.Reference) = (((Model.Account)player.Account).Id, CashShopCoinType.WCoinP, delta, "R1");
            await new SelectCharacterAction().SelectCharacterAsync(player, character.Name).ConfigureAwait(false);
            Assert.That((player.Account.WCoinP, grant.AppliedAt), Is.EqualTo((balance, isApplied ? this.World.Clock.UtcNow : (DateTime?)null)));
            var receipts = await player.PersistenceContext.GetRecentAssetOperationsAsync(grant.AccountId, 10).ConfigureAwait(false);
            Assert.That(receipts, Has.Count.EqualTo(isApplied ? 1 : 0));
            if (isApplied)
            {
                var receipt = JsonSerializer.Deserialize<CashShopBalanceReceipt>(receipts[0].Detail!)!;
                Assert.That((receipts[0].Kind, receipt.Reason, receipt.Delta, receipt.BalanceBefore, receipt.BalanceAfter, receipt.Reference), Is.EqualTo(("cashshop-grant", CashShopBalanceReason.AdminGrant, applied, current, balance, "R1")));
            }
        }
    }

    /// <summary>A price is only taken as a whole.</summary>
    /// <param name="price">The price.</param>
    /// <param name="isPaid">Whether it's taken.</param>
    [TestCase(0, true)]
    [TestCase(100, true)]
    [TestCase(101, false)]
    [TestCase(-1, false)]
    public void Pay(int price, bool isPaid)
    {
        var account = new Model.Account { WCoinC = 100 };
        Assert.That(account.TryPay(CashShopCoinType.WCoinC, price), Is.EqualTo(isPaid));
        Assert.That(account.WCoinC, Is.EqualTo(isPaid ? 100 - price : 100));
        Assert.That(account.TryChangeCoins((CashShopCoinType)9, 1, out _), Is.False);
    }

    /// <summary>The plug-ins have the ids of the contract, and only the points for play time are switched off at first.</summary>
    /// <param name="type">The plug-in.</param>
    /// <param name="id">Its id.</param>
    [TestCase(typeof(CashShopFeaturePlugIn), "8F5E4988-DB22-4313-BDBD-09A680AD92F8")]
    [TestCase(typeof(CashShopVersionPlugIn), "F93615F5-7924-4CA3-833F-A9040991C4B2")]
    [TestCase(typeof(GoblinPointsForPlayTimePlugIn), "29A6D015-A94B-4F96-A638-6134DDC9ED0C")]
    [TestCase(typeof(InventoryExtensionDeliveryPlugIn), "B53546ED-BF6D-43EE-9F51-E8663B4E663D")]
    [TestCase(typeof(VaultExtensionDeliveryPlugIn), "1F7F1A32-63DE-429D-96A5-2EEB1B0F2B5B")]
    [TestCase(typeof(SummonerCharacterCardDeliveryPlugIn), "17CF1AEA-92FE-468E-ABBA-A08A4710BC99")]
    [TestCase(typeof(RageFighterCharacterCardDeliveryPlugIn), "AAFBDBF5-82EE-48B3-8A73-882926519409")]
    public void PlugInIds(Type type, string id)
    {
        Assert.That(type.GUID, Is.EqualTo(Guid.Parse(id)));
        Assert.That(type.GetCustomAttribute<PlugInAttribute>(), Is.Not.Null);
        Assert.That(type.IsAssignableTo(typeof(IDisabledByDefault)), Is.EqualTo(type == typeof(GoblinPointsForPlayTimePlugIn)));
    }

    /// <summary>The settings which the specification gives.</summary>
    [Test]
    public void DefaultSettings()
    {
        var shop = (CashShopSettings)new CashShopFeaturePlugIn().CreateDefaultConfig();
        Assert.That((shop.ItemSalesEnabled, shop.GiftEnabled, shop.StoragePageSize), Is.EqualTo((true, true, 9)));
        var bag = (InventoryExtensionDeliveryConfiguration)new InventoryExtensionDeliveryPlugIn().CreateDefaultConfig();
        Assert.That((bag.ProductGroup, bag.ProductNumber, bag.MaximumExtensions), Is.EqualTo(((byte)14, (short)162, 2)));
        var time = (GoblinPointsForPlayTimeConfiguration)new GoblinPointsForPlayTimePlugIn().CreateDefaultConfig();
        Assert.That((time.Interval, time.Points, time.MaximumPointsPerDay), Is.EqualTo((TimeSpan.FromMinutes(15), 1, 0)));
    }
}
