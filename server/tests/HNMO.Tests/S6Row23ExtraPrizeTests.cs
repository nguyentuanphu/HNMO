// <copyright file="S6Row23ExtraPrizeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.Persistence;
using NUnit.Framework;

/// <summary>
/// Tests for Row 23 optional <see cref="ExtraEventPrize"/> support in <see cref="S6EventsPlugIn"/>:
/// Christmas (<c>/xmas</c> &amp; Snowman), Pandora mining, and Mu Rummy (<c>/rummy finish</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class S6Row23ExtraPrizeTests
{
    private string _statePath = string.Empty;

    /// <summary>Creates an isolated temp state file per test.</summary>
    [SetUp]
    public void SetUp() => this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-s6-row23-{Guid.NewGuid():N}.json");

    /// <summary>Resets static test overrides and removes the temp state file.</summary>
    [TearDown]
    public void TearDown()
    {
        ArenaRules.ActiveForTests.Value = null;
        ClassicRules.ActiveOverride = null;
        if (File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>Verifies default Row 23 extra prizes are disabled and empty.</summary>
    [Test]
    public void DefaultConfigs_Row23ExtraPrizesAreOffByDefault()
    {
        var cfg = new S6EventsConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(cfg.XMasExtraPrize.Enabled, Is.False);
            Assert.That(cfg.XMasExtraPrize.Zen, Is.Zero);
            Assert.That(cfg.XMasExtraPrize.Items, Is.Empty);

            Assert.That(cfg.MiningExtraPrize.Enabled, Is.False);
            Assert.That(cfg.MiningExtraPrize.Zen, Is.Zero);
            Assert.That(cfg.MiningExtraPrize.Items, Is.Empty);

            Assert.That(cfg.MuRummyExtraPrize.Enabled, Is.False);
            Assert.That(cfg.MuRummyExtraPrize.Zen, Is.Zero);
            Assert.That(cfg.MuRummyExtraPrize.Items, Is.Empty);
        });
    }

    /// <summary>Verifies Christmas extra prize grants once, ignores repeated cooldown claims, defers on full bag, and skips Classic/Arena.</summary>
    [Test]
    public async ValueTask Christmas_ExtraPrize_GrantsOnce_DefersFullBag_AndSkipsClassicAndArenaAsync()
    {
        var extraPrize = MakePrize(14, 14, 123_456);

        // 1. Default (disabled) gives no extra prize.
        var (p0, plugin0) = await CreateSetupAsync("xmas0", this._statePath).ConfigureAwait(false);
        plugin0.Configuration = CreateXMasConfig(this._statePath, new ExtraEventPrize());
        Assert.That(await plugin0.HandleXMasCommandAsync(p0).ConfigureAwait(false), Is.True);
        Assert.That(CountItems(p0, 14, 14), Is.Zero);
        Assert.That(await CountExtraLedgerRowsAsync(p0).ConfigureAwait(false), Is.Zero);

        // 2. Enabled grants once; repeated claim hits cooldown and does NOT grant twice.
        var state1 = Path.Combine(Path.GetTempPath(), $"hnmo-s6-row23-{Guid.NewGuid():N}.json");
        try
        {
            var (p1, plugin1) = await CreateSetupAsync("xmas1", state1).ConfigureAwait(false);
            plugin1.Configuration = CreateXMasConfig(state1, extraPrize);
            Assert.That(await plugin1.HandleXMasCommandAsync(p1).ConfigureAwait(false), Is.True);
            Assert.That(await plugin1.HandleXMasCommandAsync(p1).ConfigureAwait(false), Is.False);
            Assert.That(CountItems(p1, 14, 14), Is.EqualTo(1));
            Assert.That(await CountExtraLedgerRowsAsync(p1).ConfigureAwait(false), Is.EqualTo(1));
        }
        finally
        {
            if (File.Exists(state1))
            {
                File.Delete(state1);
            }
        }

        // 3. Full bag defers cleanly in ledger without losing the item.
        var state2 = Path.Combine(Path.GetTempPath(), $"hnmo-s6-row23-{Guid.NewGuid():N}.json");
        try
        {
            var (p2, plugin2) = await CreateSetupAsync("xmas2", state2).ConfigureAwait(false);
            await FillInventoryAsync(p2).ConfigureAwait(false);
            plugin2.Configuration = CreateXMasConfig(state2, extraPrize);
            Assert.That(await plugin2.HandleXMasCommandAsync(p2).ConfigureAwait(false), Is.True);
            Assert.That(CountItems(p2, 14, 14), Is.Zero);
            Assert.That(await CountUnclaimedExtraLedgerRowsAsync(p2).ConfigureAwait(false), Is.EqualTo(1));
        }
        finally
        {
            if (File.Exists(state2))
            {
                File.Delete(state2);
            }
        }

        // 4. Classic and Arena grant no extra prize.
        var state3 = Path.Combine(Path.GetTempPath(), $"hnmo-s6-row23-{Guid.NewGuid():N}.json");
        try
        {
            ClassicRules.ActiveOverride = true;
            var (p3, plugin3) = await CreateSetupAsync("xmas3", state3).ConfigureAwait(false);
            plugin3.Configuration = CreateXMasConfig(state3, extraPrize);
            Assert.That(await plugin3.HandleXMasCommandAsync(p3).ConfigureAwait(false), Is.True);
            Assert.That(CountItems(p3, 14, 14), Is.Zero);
            Assert.That(await CountExtraLedgerRowsAsync(p3).ConfigureAwait(false), Is.Zero);

            ClassicRules.ActiveOverride = null;
            ArenaRules.ActiveForTests.Value = true;
            p3.SelectedCharacter!.Name = "xmas3b";
            Assert.That(await plugin3.HandleXMasCommandAsync(p3).ConfigureAwait(false), Is.True);
            Assert.That(CountItems(p3, 14, 14), Is.Zero);
            Assert.That(await CountExtraLedgerRowsAsync(p3).ConfigureAwait(false), Is.Zero);
        }
        finally
        {
            if (File.Exists(state3))
            {
                File.Delete(state3);
            }
        }
    }

    /// <summary>Verifies Pandora mining extra prize grants once per success, skips failed attempts, defers on full bag, and skips Classic/Arena.</summary>
    [Test]
    public async ValueTask PandoraMining_ExtraPrize_GrantsOnce_SkipsFailure_DefersFullBag_AndSkipsClassicAndArenaAsync()
    {
        var extraPrize = MakePrize(14, 14, 222_000);

        // 1. Default (disabled) gives no extra prize.
        var (p0, plugin0) = await CreateSetupAsync("mine0", this._statePath).ConfigureAwait(false);
        await AddPandoraPickAsync(p0, durability: 20).ConfigureAwait(false);
        plugin0.Configuration = CreateMiningConfig(this._statePath, new ExtraEventPrize(), successRate: 1_000_000);
        Assert.That(await plugin0.PerformMiningAttemptAsync(p0, plugin0.Configuration, MiningTwinkleType.Small, 1).ConfigureAwait(false), Is.True);
        Assert.That(CountItems(p0, 14, 14), Is.Zero);
        Assert.That(await CountExtraLedgerRowsAsync(p0).ConfigureAwait(false), Is.Zero);

        // 2. Failed attempt gives no extra prize; successful attempt gives once.
        var (p1, plugin1) = await CreateSetupAsync("mine1", this._statePath).ConfigureAwait(false);
        await AddPandoraPickAsync(p1, durability: 20).ConfigureAwait(false);
        plugin1.Configuration = CreateMiningConfig(this._statePath, extraPrize, successRate: 0);
        Assert.That(await plugin1.PerformMiningAttemptAsync(p1, plugin1.Configuration, MiningTwinkleType.Small, 1).ConfigureAwait(false), Is.False);
        Assert.That(await CountExtraLedgerRowsAsync(p1).ConfigureAwait(false), Is.Zero);

        plugin1.Configuration = CreateMiningConfig(this._statePath, extraPrize, successRate: 1_000_000);
        Assert.That(await plugin1.PerformMiningAttemptAsync(p1, plugin1.Configuration, MiningTwinkleType.Small, 1).ConfigureAwait(false), Is.True);
        Assert.That(CountItems(p1, 14, 14), Is.EqualTo(1));
        Assert.That(await CountExtraLedgerRowsAsync(p1).ConfigureAwait(false), Is.EqualTo(1));

        // 3. Full bag defers cleanly in ledger.
        var (p2, plugin2) = await CreateSetupAsync("mine2", this._statePath).ConfigureAwait(false);
        await AddPandoraPickAsync(p2, durability: 20).ConfigureAwait(false);
        await FillInventoryAsync(p2).ConfigureAwait(false);
        plugin2.Configuration = CreateMiningConfig(this._statePath, extraPrize, successRate: 1_000_000);
        Assert.That(await plugin2.PerformMiningAttemptAsync(p2, plugin2.Configuration, MiningTwinkleType.Small, 1).ConfigureAwait(false), Is.True);
        Assert.That(CountItems(p2, 14, 14), Is.Zero);
        Assert.That(await CountUnclaimedExtraLedgerRowsAsync(p2).ConfigureAwait(false), Is.EqualTo(1));

        // 4. Classic and Arena skip extra prize.
        var (p3, plugin3) = await CreateSetupAsync("mine3", this._statePath).ConfigureAwait(false);
        await AddPandoraPickAsync(p3, durability: 20).ConfigureAwait(false);
        plugin3.Configuration = CreateMiningConfig(this._statePath, extraPrize, successRate: 1_000_000);

        ClassicRules.ActiveOverride = true;
        Assert.That(await plugin3.PerformMiningAttemptAsync(p3, plugin3.Configuration, MiningTwinkleType.Small, 1).ConfigureAwait(false), Is.True);
        Assert.That(await CountExtraLedgerRowsAsync(p3).ConfigureAwait(false), Is.Zero);

        ClassicRules.ActiveOverride = null;
        ArenaRules.ActiveForTests.Value = true;
        Assert.That(await plugin3.PerformMiningAttemptAsync(p3, plugin3.Configuration, MiningTwinkleType.Small, 1).ConfigureAwait(false), Is.True);
        Assert.That(await CountExtraLedgerRowsAsync(p3).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Verifies Mu Rummy extra prize grants once on finish, ignores repeated finish, defers on full bag, and skips Classic/Arena.</summary>
    [Test]
    public async ValueTask MuRummy_ExtraPrize_GrantsOnce_IgnoresRepeat_DefersFullBag_AndSkipsClassicAndArenaAsync()
    {
        var extraPrize = MakePrize(14, 14, 333_000);

        // 1. Default (disabled) gives no extra prize.
        var (p0, plugin0) = await CreateSetupAsync("rummy0", this._statePath).ConfigureAwait(false);
        plugin0.IsSeasonNineRealm = () => true;
        plugin0.Configuration = CreateRummyConfig(this._statePath, new ExtraEventPrize());
        await AddCardDeckAsync(p0).ConfigureAwait(false);
        Assert.That(await plugin0.HandleRummyCommandAsync(p0, "/rummy start").ConfigureAwait(false), Is.True);
        Assert.That(await plugin0.HandleRummyCommandAsync(p0, "/rummy finish").ConfigureAwait(false), Is.True);
        Assert.That(CountItems(p0, 14, 14), Is.Zero);
        Assert.That(await CountExtraLedgerRowsAsync(p0).ConfigureAwait(false), Is.Zero);

        // 2. Enabled grants once; repeated /rummy finish does not grant again.
        var (p1, plugin1) = await CreateSetupAsync("rummy1", this._statePath).ConfigureAwait(false);
        plugin1.IsSeasonNineRealm = () => true;
        plugin1.Configuration = CreateRummyConfig(this._statePath, extraPrize);
        await AddCardDeckAsync(p1).ConfigureAwait(false);
        Assert.That(await plugin1.HandleRummyCommandAsync(p1, "/rummy start").ConfigureAwait(false), Is.True);
        Assert.That(await plugin1.HandleRummyCommandAsync(p1, "/rummy finish").ConfigureAwait(false), Is.True);
        Assert.That(await plugin1.HandleRummyCommandAsync(p1, "/rummy finish").ConfigureAwait(false), Is.False);
        Assert.That(CountItems(p1, 14, 14), Is.EqualTo(1));
        Assert.That(await CountExtraLedgerRowsAsync(p1).ConfigureAwait(false), Is.EqualTo(1));

        // 3. Full bag defers cleanly in ledger.
        var (p2, plugin2) = await CreateSetupAsync("rummy2", this._statePath).ConfigureAwait(false);
        plugin2.IsSeasonNineRealm = () => true;
        plugin2.Configuration = CreateRummyConfig(this._statePath, extraPrize);
        await AddCardDeckAsync(p2).ConfigureAwait(false);
        Assert.That(await plugin2.HandleRummyCommandAsync(p2, "/rummy start").ConfigureAwait(false), Is.True);
        await FillInventoryAsync(p2).ConfigureAwait(false);
        Assert.That(await plugin2.HandleRummyCommandAsync(p2, "/rummy finish").ConfigureAwait(false), Is.True);
        Assert.That(CountItems(p2, 14, 14), Is.Zero);
        Assert.That(await CountUnclaimedExtraLedgerRowsAsync(p2).ConfigureAwait(false), Is.EqualTo(1));

        // 4. Classic and Arena skip extra prize.
        var (p3, plugin3) = await CreateSetupAsync("rummy3", this._statePath).ConfigureAwait(false);
        plugin3.IsSeasonNineRealm = () => true;
        plugin3.Configuration = CreateRummyConfig(this._statePath, extraPrize);

        ClassicRules.ActiveOverride = true;
        await AddCardDeckAsync(p3).ConfigureAwait(false);
        Assert.That(await plugin3.HandleRummyCommandAsync(p3, "/rummy start").ConfigureAwait(false), Is.True);
        Assert.That(await plugin3.HandleRummyCommandAsync(p3, "/rummy finish").ConfigureAwait(false), Is.True);
        Assert.That(await CountExtraLedgerRowsAsync(p3).ConfigureAwait(false), Is.Zero);

        ClassicRules.ActiveOverride = null;
        ArenaRules.ActiveForTests.Value = true;
        await AddCardDeckAsync(p3).ConfigureAwait(false);
        Assert.That(await plugin3.HandleRummyCommandAsync(p3, "/rummy start").ConfigureAwait(false), Is.True);
        Assert.That(await plugin3.HandleRummyCommandAsync(p3, "/rummy finish").ConfigureAwait(false), Is.True);
        Assert.That(await CountExtraLedgerRowsAsync(p3).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// Verifies that if a stop happens after queueing rewards and before the finished Rummy game is cleared,
    /// finishing the same game again refuses duplicate main and extra prizes; also verifies legacy saved games
    /// without a GameId get one persisted on load.
    /// </summary>
    [Test]
    public async ValueTask MuRummy_Finish_StopBeforeClear_FinishAgain_GrantsOnlyOnePrizeAsync()
    {
        var extraPrize = MakePrize(14, 14, 333_000);
        var (player, plugin) = await CreateSetupAsync("rummy_stop", this._statePath).ConfigureAwait(false);
        plugin.IsSeasonNineRealm = () => true;
        plugin.Configuration = CreateRummyConfig(this._statePath, extraPrize);

        var store = S6EventsStore.Open(this._statePath);
        var legacyGame = new MuRummyGameState { Deck = [], Hand = [], Score = 0, Revision = 1, GameId = string.Empty };
        store.SaveMuRummyGame("rummy_stop", legacyGame);

        var loaded = store.GetMuRummyGame("rummy_stop")!;
        Assert.That(loaded.GameId, Is.Not.Empty);
        var persistedAgain = store.GetMuRummyGame("rummy_stop")!;
        Assert.That(persistedAgain.GameId, Is.EqualTo(loaded.GameId));

        Assert.That(await plugin.HandleRummyCommandAsync(player, "/rummy finish").ConfigureAwait(false), Is.True);
        var moneyAfterFirst = player.Money;
        var itemsAfterFirst = CountItems(player, 14, 14);
        var extraRowsAfterFirst = await CountExtraLedgerRowsAsync(player).ConfigureAwait(false);

        // Simulate a stop right before SaveMuRummyGame(charName, null) ran: the same game is still on disk.
        store.SaveMuRummyGame("rummy_stop", loaded);
        Assert.That(await plugin.HandleRummyCommandAsync(player, "/rummy finish").ConfigureAwait(false), Is.True);

        var extraRowsAfterSecond = await CountExtraLedgerRowsAsync(player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(moneyAfterFirst));
            Assert.That(CountItems(player, 14, 14), Is.EqualTo(itemsAfterFirst));
            Assert.That(extraRowsAfterSecond, Is.EqualTo(extraRowsAfterFirst));
        });
    }

    private static async ValueTask<(Player Player, S6EventsPlugIn PlugIn)> CreateSetupAsync(string name, string statePath)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = name };
        player.SelectedCharacter!.Name = name;
        var cfg = player.GameContext.Configuration;
        cfg.MaximumInventoryMoney = int.MaxValue;
        cfg.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 41, Width = 1, Height = 1, Durability = 255, Name = "Pandora Pick", IsActive = true });
        cfg.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, Name = "Jewel of Bless", IsActive = true });
        cfg.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1, Name = "Jewel of Soul", IsActive = true });
        cfg.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 215, Width = 1, Height = 1, Durability = 24, Name = "Card Piece", IsActive = true });
        cfg.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 216, Width = 1, Height = 1, Durability = 1, Name = "Card Deck", IsActive = true });
        cfg.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1, Name = "Apple", IsActive = true });

        player.GameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        player.GameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
        var plugIn = S6EventsPlugIn.Get(player.GameContext)!;
        plugIn.Configuration = new S6EventsConfiguration { Enabled = true, FileName = statePath };
        return (player, plugIn);
    }

    private static ExtraEventPrize MakePrize(int group, short number, int zen) => new()
    {
        Enabled = true,
        Zen = zen,
        Items = [new ExtraEventPrizeItem { Group = group, Number = number, Count = 1, Level = 0, ChancePercent = 100 }],
    };

    private static S6EventsConfiguration CreateXMasConfig(string statePath, ExtraEventPrize prize) => new()
    {
        Enabled = true,
        XMasEnabled = true,
        XMasMinReset = 0,
        XMasGiftCooldownMinutes = 60,
        XMasGiftsPerAccountPerDay = 0,
        XMasFirstDay = string.Empty,
        XMasLastDay = string.Empty,
        XMasExtraPrize = prize,
        FileName = statePath,
    };

    private static S6EventsConfiguration CreateMiningConfig(string statePath, ExtraEventPrize prize, int successRate) => new()
    {
        Enabled = true,
        MiningEnabled = true,
        MiningChanceDenominator = 1_000_000,
        MiningSmallRates = [successRate, successRate, successRate, successRate, successRate],
        MiningExtraPrize = prize,
        FileName = statePath,
    };

    private static S6EventsConfiguration CreateRummyConfig(string statePath, ExtraEventPrize prize) => new()
    {
        Enabled = true,
        MuRummyEnabled = true,
        MuRummyExtraPrize = prize,
        FileName = statePath,
    };

    private static async ValueTask AddPandoraPickAsync(Player player, byte durability)
    {
        var def = player.GameContext.Configuration.Items.First(i => i.Group == 0 && i.Number == 41);
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.Durability = durability;
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);
    }

    private static async ValueTask AddCardDeckAsync(Player player)
    {
        var def = player.GameContext.Configuration.Items.First(i => i.Group == 14 && i.Number == 216);
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.Durability = 1;
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);
    }

    private static async ValueTask FillInventoryAsync(Player player)
    {
        var fillerDef = player.GameContext.Configuration.Items.First(i => i.Group == 14 && i.Number == 0);
        for (byte slot = 12; slot < 76; slot++)
        {
            if (player.Inventory!.GetItem(slot) is not null)
            {
                continue;
            }

            var filler = player.PersistenceContext.CreateNew<Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            await player.Inventory.AddItemAsync(slot, filler).ConfigureAwait(false);
        }
    }

    private static int CountItems(Player player, int group, short number) =>
        player.Inventory!.Items.Count(i => i.Definition is { } d && d.Group == group && d.Number == number);

    private static async ValueTask<int> CountExtraLedgerRowsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var accountId = player.Account!.GetId();
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false))
            .Count(op => op.AccountId == accountId && op.Kind == EventExtraPrizeService.WaitingRewardKind);
    }

    private static async ValueTask<int> CountUnclaimedExtraLedgerRowsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var accountId = player.Account!.GetId();
        var rows = (await context.GetAsync<AssetOperation>().ConfigureAwait(false))
            .Where(op => op.AccountId == accountId)
            .ToList();
        var queued = rows.Count(op => op.Kind == EventExtraPrizeService.WaitingRewardKind);
        var delivered = rows.Count(op => op.Kind == EventExtraPrizeService.WaitingRewardKind + "-delivery");
        return queued - delivered;
    }
}
