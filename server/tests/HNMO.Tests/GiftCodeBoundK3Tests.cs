// <copyright file="GiftCodeBoundK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// K3 review #6: a gift code's items carry the code's own bound choice and trace (the admin who saved it and the
/// reason). Goods delivered the same way that are not a gift code (a Jewel Bank withdrawal, a market purchase) are not
/// tagged as gifts at all.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GiftCodeBoundK3Tests
{
    /// <summary>Starts with an empty tag registry.</summary>
    [SetUp]
    public void SetUp() => GiftItemRegistry.ResetForTests();

    /// <summary>Cleans up.</summary>
    [TearDown]
    public void TearDown() => GiftItemRegistry.ResetForTests();

    /// <summary>The code's bound choice is used, not the host's default, and the trace is the code's.</summary>
    /// <param name="bound">The code's bound choice.</param>
    /// <returns>The test task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AGiftCodeKeepsItsBoundChoiceAndTraceAsync(bool bound)
    {
        var (player, bless) = await CreatePlayerAsync().ConfigureAwait(false);
        var reward = new GiftCodeOwedReward
        {
            IsGiftCode = true,
            Code = "LAUNCH",
            Bound = bound,
            GrantedBy = "owner",
            Reason = "Launch week prize",
            Items = [new GiftCodeItem { Group = 14, Number = 13, Count = 1 }],
        };

        Assert.That(await GiftCodeRewards.GiveGoodsAsync(player, reward).ConfigureAwait(false), Is.True);

        var item = player.Inventory!.Items.Single(i => i.Definition == bless);
        var tag = GiftItemRegistry.GetTag(item.Serial);
        Assert.That(tag, Is.Not.Null);
        Assert.That(tag!.IsBound, Is.EqualTo(bound));
        Assert.That(tag.GrantedBy, Is.EqualTo("owner"));
        Assert.That(tag.Reason, Is.EqualTo("Launch week prize"));
        Assert.That(tag.Source, Is.EqualTo("GiftCode"));
    }

    /// <summary>Goods that are not a gift code (here a Jewel Bank withdrawal) get no gift tag, so they stay tradable.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GoodsThatAreNotAGiftCodeAreNotTaggedAsync()
    {
        var (player, bless) = await CreatePlayerAsync().ConfigureAwait(false);
        var withdrawal = new GiftCodeOwedReward { Items = [new GiftCodeItem { Group = 14, Number = 13, Count = 1 }] };

        Assert.That(await GiftCodeRewards.GiveGoodsAsync(player, withdrawal).ConfigureAwait(false), Is.True);

        var item = player.Inventory!.Items.Single(i => i.Definition == bless);
        Assert.That(GiftItemRegistry.GetTag(item.Serial), Is.Null);
        Assert.That(GiftItemRegistry.IsBound(item.Serial), Is.False);
    }

    /// <summary>
    /// The count of a gift code, a top-up milestone, a lucky number or an exchange means single pieces: 1 potion is one potion.
    /// A stack which the market or the escrow stored keeps its size, and equipment is given one by one.
    /// </summary>
    /// <param name="number">The number of the item: 1 a potion which is sold as 3, 2 a sword.</param>
    /// <param name="count">The count.</param>
    /// <param name="durability">The durability of the entry.</param>
    /// <param name="expected">The durability of each given item.</param>
    /// <returns>The test task.</returns>
    [TestCase(1, 1, 0, new[] { 1 })]
    [TestCase(1, 7, 0, new[] { 1, 3, 3 })]
    [TestCase(1, 1, 2, new[] { 2 })]
    [TestCase(1, 2, 3, new[] { 3, 3 })]
    [TestCase(2, 2, 0, new[] { 20, 20 })]
    public async Task CountMeansPiecesAsync(int number, int count, int durability, int[] expected)
    {
        var (player, _) = await CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Items.Add(new BasicModel.ItemDefinition { Group = 9, Number = 1, Width = 1, Height = 1, Durability = 3 });
        player.GameContext.Configuration.Items.Add(new BasicModel.ItemDefinition { Group = 9, Number = 2, Width = 1, Height = 1, Durability = 20, ItemSlot = new BasicModel.ItemSlotType() });
        var reward = new GiftCodeOwedReward { Items = [new GiftCodeItem { Group = 9, Number = (short)number, Count = count, Durability = (byte)durability }] };

        Assert.That(await GiftCodeRewards.GiveGoodsAsync(player, reward).ConfigureAwait(false), Is.True);

        Assert.That(player.Inventory!.Items.Where(i => i.Definition?.Group == 9).Select(i => (int)i.Durability).Order(), Is.EqualTo(expected));
    }

    private static async Task<(Player Player, BasicModel.ItemDefinition Bless)> CreatePlayerAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var bless = new BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);
        return (player, bless);
    }
}
