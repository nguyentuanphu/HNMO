// <copyright file="EventRewardLedgerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.Persistence;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Item and Zen rewards of the S6 and Season 9 events are queued before they are given, and given in one transaction with
/// the "delivered" mark of their waiting row: once, never lost. REBUILD of d2855a06.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EventRewardLedgerTests
{
    private const byte FirstBagSlot = 12;

    private string _file = null!;

    /// <summary>Uses a state file of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-event-rewards-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes the state file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>A reward for an online player with room is queued, delivered and marked delivered; a retried grant with the same reference gives nothing more.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnS6RewardIsQueuedThenDeliveredOnceAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var money = player.Money;

        await GrantS6Async(plugIn, player, "s6-test-once").ConfigureAwait(false);
        await GrantS6Async(plugIn, player, "s6-test-once").ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "two jewels, once");
        Assert.That(player.Money, Is.EqualTo(money + 1000), "the Zen once");
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
        var rows = await RowsAsync(player).ConfigureAwait(false);
        Assert.That(rows.Count(r => r.Kind == S6EventsPlugIn.WaitingRewardKind), Is.EqualTo(1), "one queued row with its payload");
        Assert.That(rows.Single(r => r.Kind == S6EventsPlugIn.WaitingRewardKind).Detail, Does.Contain("\"ItemCount\":2"));
        Assert.That(rows.Count(r => r.Kind == S6EventsPlugIn.WaitingRewardKind + "-delivery"), Is.EqualTo(1), "one delivery receipt");
    }

    /// <summary>A full bag leaves the reward waiting (nothing given, not even the Zen); with room, the next login delivers it once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFullBagKeepsTheRewardWaitingAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var fillers = await FillBagAsync(player).ConfigureAwait(false);
        var money = player.Money;

        await GrantS6Async(plugIn, player, "s6-test-full").ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
        Assert.That(player.Money, Is.EqualTo(money));
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(S6EventsStore.Open(this._file).Snapshot().OwedRewards, Is.Empty, "it waits in the database, not in the state file");

        foreach (var filler in fillers)
        {
            await player.Inventory.RemoveItemAsync(filler).ConfigureAwait(false);
        }

        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "delivered once");
        Assert.That(player.Money, Is.EqualTo(money + 1000));
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Zen at the cap leaves the whole reward waiting.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CappedZenKeepsTheRewardWaitingAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = 5000;
        player.Money = 4500;

        await GrantS6Async(plugIn, player, "s6-test-cap").ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(4500));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero, "the items wait with the Zen");
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>A delivery whose save fails leaves the bag and the money as they were; the reward keeps waiting and comes once later.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFailedSaveTakesTheRewardBackAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var money = player.Money;
        var fails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => fails);

        await GrantS6Async(plugIn, player, "s6-test-fail").ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero, "taken back");
        Assert.That(player.Money, Is.EqualTo(money), "taken back");
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));

        fails = false;
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "delivered once");
        Assert.That(player.Money, Is.EqualTo(money + 1000));
    }

    /// <summary>A reward which an earlier version kept in the state file moves into the database with its own id and is delivered once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARewardFromTheStateFileIsDeliveredOnceAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var stored = new S6EventsOwedReward
        {
            LoginName = player.Account!.LoginName,
            CharacterName = player.SelectedCharacter!.Name,
            ItemGroup = jewel.Group,
            ItemNumber = jewel.Number,
            ItemCount = 1,
            ReasonEn = "old",
            ReasonVi = "cũ",
        };
        S6EventsStore.Open(this._file).QueueOwedReward(stored);

        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
        Assert.That(S6EventsStore.Open(this._file).Snapshot().OwedRewards, Is.Empty);
        var row = (await RowsAsync(player).ConfigureAwait(false)).Single(r => r.Kind == S6EventsPlugIn.WaitingRewardKind);
        Assert.That(row.Id, Is.EqualTo(Guid.Parse(stored.RewardId)), "the same id");
        Assert.That(row.PendingCount, Is.Zero);
    }

    /// <summary>The same for the Season 9 events: queued, delivered once, a retried grant gives nothing more.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnS9RewardIsQueuedThenDeliveredOnceAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "s9-reward-test" };
        var jewel = AddJewel(context);
        var plugIn = new SeasonNineEventsPlugIn { Configuration = new SeasonNineEventsConfiguration { Enabled = true, FileName = this._file } };
        var money = player.Money;

        for (var i = 0; i < 2; i++)
        {
            await plugIn.DeliverRewardAsync(context, player, player.Account.LoginName, player.SelectedCharacter!.Name, 700, 0, default, jewel.Group, jewel.Number, 0, 1, "test", "thử", plugIn.Configuration, "s9-test-once").ConfigureAwait(false);
        }

        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(money + 700));
        Assert.That(SeasonNineEventsStore.Open(this._file).Snapshot().OwedRewards, Is.Empty);
        Assert.That(await WaitingAsync(player, SeasonNineEventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
    }

    private static ValueTask GrantS6Async(S6EventsPlugIn plugIn, Player player, string reference)
        => plugIn.DeliverRewardAsync(player.GameContext, player, player.Account!.LoginName, player.SelectedCharacter!.Name, 1000, 0, default, 14, 13, 0, 2, "test", "thử", plugIn.Configuration!, reference);

    private static async Task<int> WaitingAsync(Player player, string kind)
        => (await player.PersistenceContext.GetPendingAssetOperationsAsync(player.Account!.GetId()).ConfigureAwait(false)).Count(row => row.Kind == kind);

    private static async Task<List<AssetOperation>> RowsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Where(r => r.AccountId == player.Account!.GetId()).ToList();
    }

    private static BasicModel.ItemDefinition AddJewel(IGameContext context)
    {
        var jewel = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(jewel);
        return jewel;
    }

    private static async Task<List<Item>> FillBagAsync(Player player)
    {
        var filler = new BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(filler);
        var items = new List<Item>();
        for (var slot = FirstBagSlot; slot < FirstBagSlot + 64; slot++)
        {
            if (player.Inventory!.GetItem((byte)slot) is not null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            item.ItemSlot = (byte)slot;
            await player.Inventory.AddItemAsync((byte)slot, item).ConfigureAwait(false);
            items.Add(item);
        }

        return items;
    }

    private async Task<(S6EventsPlugIn PlugIn, Player Player, BasicModel.ItemDefinition Jewel)> CreateS6Async()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "s6-reward-test" };
        var jewel = AddJewel(context);
        var plugIn = new S6EventsPlugIn { Configuration = new S6EventsConfiguration { Enabled = true, FileName = this._file } };
        return (plugIn, player, jewel);
    }
}
