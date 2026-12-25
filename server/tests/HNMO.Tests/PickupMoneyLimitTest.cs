// <copyright file="PickupMoneyLimitTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using Moq;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>
/// Tests the reply to a player who can't pick up money, because the money limit of the inventory is reached.
/// </summary>
[TestFixture]
public class PickupMoneyLimitTest
{
    /// <summary>
    /// The player gets a message about the reason, but only once in a while: the client may request the same drop again and again.
    /// The money stays on the ground.
    /// </summary>
    /// <param name="language">The language of the player.</param>
    /// <param name="expectedMessage">The expected message.</param>
    [TestCase("en", "You can't carry more zen.")]
    [TestCase("vi", "Bạn không thể mang thêm Zen.")]
    public async ValueTask PlayerIsToldAboutTheLimitAsync(string language, string expectedMessage)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo(language);
        player.GameContext.Configuration.MaximumInventoryMoney = 1000;
        player.GameContext.Configuration.ClampMoneyOnPickup = false;
        player.Money = 900;
        var drop = new DroppedMoney(200, player.Position, player.CurrentMap!);
        await player.CurrentMap!.AddAsync(drop).ConfigureAwait(false);
        var action = new PickupItemAction();

        await action.PickupItemAsync(player, drop.Id).ConfigureAwait(false);
        await action.PickupItemAsync(player, drop.Id).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(900));
        Assert.That(player.CurrentMap.GetDrop(drop.Id), Is.SameAs(drop));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IItemPickUpFailedPlugIn>()!).Verify(v => v.ItemPickUpFailedAsync(ItemPickFailReason.General), Times.Exactly(2));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(v => v.ShowMessageAsync(expectedMessage, MessageType.BlueNormal), Times.Once);
    }
}
