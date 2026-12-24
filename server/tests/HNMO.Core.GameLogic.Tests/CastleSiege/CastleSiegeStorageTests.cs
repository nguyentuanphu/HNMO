// <copyright file="CastleSiegeStorageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.CastleSiege;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what is saved, and that nobody loses or wins something when a save fails.</summary>
[TestFixture]
internal class CastleSiegeStorageTests : CastleSiegeTestBase
{
    private SiegeStorage _storage = null!;

    /// <summary>Lets the only guild own the castle, whose treasury has 1000.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpStorageAsync()
    {
        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId, data.TaxStore, data.TributeMoney) = (true, owner.Id, 3, 1000)).ConfigureAwait(false);
        (this.World.PersistenceContextProvider, this._storage) = SiegeStorage.Create(this.World.PersistenceContextProvider);
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00:00").ConfigureAwait(false);
    }

    /// <summary>If the player can't be saved, the money stays in the treasury.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithdrawAsync()
    {
        var (master, views) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        this._storage.CanSave = kind => kind != SiegeStorage.PlayerData;
        await this.Siege.WithdrawAsync(master, 400).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.One.EqualTo("tribute Failed 0"));
        Assert.That((master.Money, (await this.LoadAsync().ConfigureAwait(false)).TributeMoney), Is.EqualTo((0, 1000L)));

        this._storage.CanSave = _ => true;
        var saved = this.LogSaves(() => master.Money);
        await this.Siege.WithdrawAsync(master, 400).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.One.EqualTo("tribute Success 400"));
        Assert.That((master.Money, (await this.LoadAsync().ConfigureAwait(false)).TributeMoney), Is.EqualTo((400, 600L)));
        Assert.That(saved, Has.One.EqualTo("player 400"));
    }

    /// <summary>If the player can't be saved, it keeps its mark, which doesn't count. Of a stack only one piece is taken.</summary>
    /// <param name="pieces">The size of the stack.</param>
    /// <returns>The task.</returns>
    [TestCase(1)]
    [TestCase(3)]
    public async Task MarkAsync(int pieces)
    {
        var guild = (await this.LoadAsync().ConfigureAwait(false)).OwnerGuildId!.Value;
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00").ConfigureAwait(false);
        await this.RegisterAsync((guild, 0)).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        await AddItemAsync(master, 21, 12, pieces, 3).ConfigureAwait(false);
        this._storage.CanSave = kind => kind != SiegeStorage.PlayerData;
        await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.One.EqualTo("siege mark Failed Owner 0"));
        Assert.That(DescribeBag(master), Is.EqualTo($"12:{pieces}"));
        Assert.That((await this.Siege.GetRegistrationsAsync().ConfigureAwait(false)).Single().Marks, Is.Zero);

        this._storage.CanSave = _ => true;
        await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.One.EqualTo("siege mark Success Owner 1"));
        Assert.That(DescribeBag(master), Is.EqualTo(pieces == 1 ? string.Empty : $"12:{pieces - 1}"));
    }

    /// <summary>If the second jewel can't be taken, the first one and the money come back, and that is saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpgradeWithoutPlayerAsync()
    {
        var (master, views) = await this.PrepareUpgradeAsync().ConfigureAwait(false);
        var count = 0;
        this._storage.CanSave = kind => kind != SiegeStorage.PlayerData || ++count != 2;
        var saved = this.LogSaves(() => $"{master.Money} {DescribeBag(master)}");
        await this.Siege.UpgradeStructureAsync(master, 277, 1, CastleSiegeUpgradeType.Defense, 2).ConfigureAwait(false);
        var log = views.TakeLog();
        Assert.That(log, Has.One.EqualTo("structure upgraded Failed 277/1 Defense 2").And.One.EqualTo("new 12 x1"));
        Assert.That((master.Money, DescribeBag(master)), Is.EqualTo((5000, "12:1 13:5")));
        Assert.That(saved.Where(x => x.StartsWith(SiegeStorage.PlayerData, StringComparison.Ordinal)), Is.EqualTo(new[] { "player 3000 13:5", "player 5000 12:1 13:5" }));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Single(x => x is { MonsterNumber: 277, InstanceId: 1 }).DefenseLevel, Is.EqualTo(1));
    }

    /// <summary>If the castle can't be stored, the player gets everything back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpgradeWithoutCastleAsync()
    {
        var (master, views) = await this.PrepareUpgradeAsync().ConfigureAwait(false);
        this._storage.CanSave = kind => kind != nameof(CastleSiegeData);
        Assert.That(async () => await this.Siege.UpgradeStructureAsync(master, 277, 1, CastleSiegeUpgradeType.Defense, 2).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(views.TakeLog(), Has.One.EqualTo("new 12 x1").And.One.EqualTo("durability 5").And.None.StartsWith("structure"));
        Assert.That((master.Money, DescribeBag(master)), Is.EqualTo((5000, "12:1 13:5")));
    }

    /// <summary>Who pays only with money is saved before the castle, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyAsync()
    {
        await this.StoreAsync((data, _) => data.NpcStates.Single(x => x is { MonsterNumber: 277, InstanceId: 1 }).CurrentHp = 0).ConfigureAwait(false);
        var (master, _) = await this.ComeAsync("Master", 1, money: 9_500_001).ConfigureAwait(false);
        var saved = this.LogSaves(() => master.Money);
        await this.Siege.BuyStructureAsync(master, 277, 1).ConfigureAwait(false);
        Assert.That(saved, Is.EqualTo(new[] { "player 1", "CastleSiegeData 1" }));
    }

    /// <summary>What couldn't be stored isn't told as a success.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NotStoredAsync()
    {
        await this.AddGuildAsync("Lions").ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        var (lion, lionViews) = await this.ComeAsync("Lion", 2).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "12:00").ConfigureAwait(false);
        views.TakeLog();
        lionViews.TakeLog();
        this._storage.CanSave = kind => kind == SiegeStorage.PlayerData;
        Assert.That(async () => await this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.Store, 1).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(async () => await this.Siege.RegisterAsync(lion).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(views.TakeLog().Concat(lionViews.TakeLog()), Is.Empty);
    }

    /// <summary>The servers and the players change the castle one after the other.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneAfterTheOtherAsync()
    {
        var (master, _) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        var isDone = new TaskCompletionSource();
        this._storage.Saving = kind => kind == nameof(CastleSiegeData) ? isDone.Task : Task.CompletedTask;
        this._storage.Opened.Clear();
        var first = this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.Store, 1).AsTask();
        var second = this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.ChaosMachine, 2).AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._storage.Opened, Is.EqualTo(new[] { nameof(CastleSiegeData) }));
        isDone.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Limit).ConfigureAwait(false);
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That((data.TaxStore, data.TaxChaos), Is.EqualTo(((byte)1, (byte)2)));
    }

    /// <summary>A tax which couldn't be stored is stored later, and only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTaxAsync()
    {
        var (buyer, _) = await this.ComeAsync("Buyer", money: 10_300).ConfigureAwait(false);
        Assert.That(await new CastleSiegeTaxProvider().TryPayStoreCostAsync(buyer, 10_000).ConfigureAwait(false), Is.True);
        this._storage.IsClosed = true;
        Assert.That(async () => await this.GoToAsync(DayOfWeek.Sunday, "12:00:30").ConfigureAwait(false), Throws.Exception);
        this._storage.IsClosed = false;
        foreach (var time in new[] { "12:01:00", "12:01:30", "12:02:00" })
        {
            await this.GoToAsync(DayOfWeek.Sunday, time).ConfigureAwait(false);
            Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.EqualTo(1300), time);
        }
    }

    /// <summary>A reward is shown, and saved with the player.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PendingRewardAsync()
    {
        var (player, views) = await this.ComeAsync("Winner").ConfigureAwait(false);
        var kind = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(kind);
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration))
        {
            var reward = context.CreateNew<CastleSiegePendingReward>();
            (reward.CharacterId, reward.ItemDefinitionId) = (player.SelectedCharacter!.Id, kind.Id);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var saved = this.LogSaves(() => player.Inventory!.Items.Count());
        await new CastleSiegePendingRewardPlugIn().PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "new 12 x1" }));
        Assert.That(saved, Is.EqualTo(new[] { "player 1" }));
    }

    private static string DescribeBag(Player player) => string.Join(' ', player.Inventory!.Items.OrderBy(x => x.ItemSlot).Select(x => $"{x.ItemSlot}:{x.Durability}"));

    private static async Task AddItemAsync(Player player, short number, byte slot, int pieces, byte level = 0)
    {
        var item = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = number, Width = 1, Height = 1, Durability = 10 });
        (item.Level, item.Durability) = (level, pieces);
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        ((PlayerViews)player.ViewPlugIns).TakeLog();
    }

    private async Task<(Player Player, PlayerViews Views)> PrepareUpgradeAsync()
    {
        await this.StoreAsync((data, _) => data.NpcStates.Single(x => x is { MonsterNumber: 277, InstanceId: 1 }).DefenseLevel = 1).ConfigureAwait(false);
        var result = await this.ComeAsync("Master", 1, money: 5000).ConfigureAwait(false);
        await AddItemAsync(result.Player, 31, 12, 1).ConfigureAwait(false);
        await AddItemAsync(result.Player, 31, 13, 5).ConfigureAwait(false);
        return result;
    }

    /// <summary>Logs what is saved from now on, each time with a value of this moment.</summary>
    private List<string> LogSaves(Func<object> getValue)
    {
        var result = new List<string>();
        this._storage.Saved = kind => result.Add($"{kind} {getValue()}");
        return result;
    }
}
