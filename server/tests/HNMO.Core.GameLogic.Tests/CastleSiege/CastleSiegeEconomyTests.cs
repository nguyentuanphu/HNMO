// <copyright file="CastleSiegeEconomyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the taxes, the treasury, the hunting zone and the structures of the castle.</summary>
[TestFixture]
internal class CastleSiegeEconomyTests : CastleSiegeTestBase
{
    /// <summary>Lets the first guild own the castle. The second one belongs to its alliance, the third one doesn't.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpOwnerAsync()
    {
        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        await this.AddGuildAsync("Ally", alliance: owner).ConfigureAwait(false);
        await this.AddGuildAsync("Other").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId, data.TaxStore, data.TaxChaos, data.TaxHunt) = (true, owner.Id, 3, 1, 50_000)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00:00").ConfigureAwait(false);
    }

    /// <summary>The taxes of shops and the chaos machine (RSS-24), from which the alliance of the owner is free (RSS-25).</summary>
    /// <param name="guild">The guild of the player.</param>
    /// <param name="price">The price.</param>
    /// <param name="storeTax">The tax in the shop.</param>
    /// <param name="chaosTax">The tax at the chaos machine.</param>
    /// <returns>The task.</returns>
    [TestCase(0u, 3_333_333, 99_999, 33_333)]
    [TestCase(3u, 3_333_333, 99_999, 33_333)]
    [TestCase(1u, 5_000_000, 0, 0)]
    [TestCase(2u, 5_000_000, 0, 0)]
    public async Task TaxesAsync(uint guild, int price, int storeTax, int chaosTax)
    {
        var (player, _) = await this.ComeAsync("Buyer", guild, GuildPosition.NormalMember, price + storeTax).ConfigureAwait(false);
        var taxes = new CastleSiegeTaxProvider();
        Assert.That(await taxes.TryPayStoreCostAsync(player, price + 1).ConfigureAwait(false), Is.False);
        Assert.That(await taxes.TryPayStoreCostAsync(player, price).ConfigureAwait(false), Is.True);
        Assert.That(player.Money, Is.Zero);
        player.TryAddMoney(price);
        Assert.That(await taxes.TryPayChaosCostAsync(player, price).ConfigureAwait(false), Is.True, "Only the chaos machine takes the tax.");
        await TalkAsync(player, 238, NpcWindow.ChaosMachine).ConfigureAwait(false);
        player.TryAddMoney(price + chaosTax);
        Assert.That(await taxes.TryPayChaosCostAsync(player, price).ConfigureAwait(false), Is.True);
        Assert.That(player.Money, Is.Zero);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00:29").ConfigureAwait(false);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.Zero);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00:30").ConfigureAwait(false);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.EqualTo(storeTax + chaosTax));
    }

    /// <summary>Without an owner nobody pays taxes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoOwnerAsync()
    {
        await this.StoreAsync((data, _) => data.IsOccupied = false).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:01").ConfigureAwait(false);
        var (player, _) = await this.ComeAsync("Buyer", money: 100).ConfigureAwait(false);
        Assert.That(await new CastleSiegeTaxProvider().TryPayStoreCostAsync(player, 100).ConfigureAwait(false), Is.True);
        Assert.That(await new CastleSiegeTaxProvider().TryPayHuntEntryFeeAsync(player).ConfigureAwait(false), Is.True);
    }

    /// <summary>The price for the hunting zone goes into the treasury.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HuntFeeAsync()
    {
        var taxes = new CastleSiegeTaxProvider();
        var (guest, _) = await this.ComeAsync("Guest", money: 60_000).ConfigureAwait(false);
        var (ally, _) = await this.ComeAsync("Ally", 2).ConfigureAwait(false);
        Assert.That(await taxes.TryPayHuntEntryFeeAsync(ally).ConfigureAwait(false), Is.True);
        Assert.That(await taxes.TryPayHuntEntryFeeAsync(guest).ConfigureAwait(false), Is.True);
        Assert.That(await taxes.TryPayHuntEntryFeeAsync(guest).ConfigureAwait(false), Is.False);
        Assert.That(guest.Money, Is.EqualTo(10_000));
        await this.GoToAsync(DayOfWeek.Sunday, "12:00:30").ConfigureAwait(false);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.EqualTo(50_000));
    }

    /// <summary>The treasury (RSS-26): the owner can take as much as there is, and as fits into the bag.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithdrawAsync()
    {
        await this.StoreAsync((data, _) => data.TributeMoney = 120_000_000).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:01").ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        var (assistant, assistantViews) = await this.ComeAsync("Assistant", 1, GuildPosition.AssistantMaster).ConfigureAwait(false);
        await this.Siege.WithdrawAsync(assistant, 1).ConfigureAwait(false);
        Assert.That(assistantViews.TakeLog(), Is.EqualTo(new[] { "tribute NotAuthorized 0" }));
        foreach (var amount in new uint[] { 35_000_000, 0, 55_000_000, 30_000_001, uint.MaxValue })
        {
            await this.Siege.WithdrawAsync(master, amount).ConfigureAwait(false);
        }

        Assert.That(TakeResults(), Is.EqualTo(new[] { "tribute Success 35000000", "tribute Failed 0", "tribute Success 55000000", "tribute Failed 0", "tribute Failed 0" }));
        Assert.That(master.Money, Is.EqualTo(90_000_000));
        this.World.Configuration.MaximumInventoryMoney = 100_000_000;
        foreach (var amount in new uint[] { 10_000_001, 10_000_000 })
        {
            await this.Siege.WithdrawAsync(master, amount).ConfigureAwait(false);
        }

        Assert.That(TakeResults(), Is.EqualTo(new[] { "tribute Failed 0", "tribute Success 10000000" }));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.EqualTo(20_000_000));

        string[] TakeResults() => [.. views.TakeLog().Where(x => x.StartsWith("tribute", StringComparison.Ordinal))];
    }

    /// <summary>The owner can take the taxes at once, before they are stored. A new owner gets none of them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTributeAsync()
    {
        var taxes = new CastleSiegeTaxProvider();
        var (master, views) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        var (guest, _) = await this.ComeAsync("Guest", money: 100_000).ConfigureAwait(false);
        Assert.That(await taxes.TryPayHuntEntryFeeAsync(guest).ConfigureAwait(false), Is.True);
        await this.Siege.WithdrawAsync(master, 50_000).ConfigureAwait(false);
        Assert.That((master.Money, views.TakeLog().Contains("tribute Success 50000")), Is.EqualTo((50_000, true)));
        Assert.That(await taxes.TryPayHuntEntryFeeAsync(guest).ConfigureAwait(false), Is.True);
        Assert.That((await this.PlugIn.Administration.SetOwnerAsync(this.Game, "Other").ConfigureAwait(false)).IsSuccess, Is.True);
        await this.GoToAsync(DayOfWeek.Sunday, "12:01").ConfigureAwait(false);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.Zero);
    }

    /// <summary>If the data of the player can't be stored, the money stays in the treasury.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithdrawWithoutStoringAsync()
    {
        await this.StoreAsync((data, _) => data.TributeMoney = 1000).ConfigureAwait(false);
        var saves = this.WatchSaves();
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:01").ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1, money: 5).ConfigureAwait(false);
        saves.IsFailing = true;
        await this.Siege.WithdrawAsync(master, 600).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Does.Contain("tribute Failed 0"));
        Assert.That((master.Money, (await this.LoadAsync().ConfigureAwait(false)).TributeMoney), Is.EqualTo((5, 1000L)));
    }

    /// <summary>The guild master of the owner changes the taxes, and everybody is told.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangeTaxesAsync()
    {
        var (master, views) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        var (assistant, assistantViews) = await this.ComeAsync("Assistant", 1, GuildPosition.AssistantMaster).ConfigureAwait(false);
        var (other, otherViews) = await this.ComeAsync("Other", 3).ConfigureAwait(false);
        Array.ForEach([views, assistantViews, otherViews], x => x.TakeLog());
        await this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.Store, 2).ConfigureAwait(false);
        await this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.ChaosMachine, 4).ConfigureAwait(false);
        await this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.ChaosMachine, 3).ConfigureAwait(false);
        await this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.HuntingZoneEntranceFee, 300_000).ConfigureAwait(false);
        await this.Siege.ChangeTaxAsync(other, CastleSiegeTaxType.Store, 0).ConfigureAwait(false);
        await this.Siege.ChangeTaxAsync(assistant, CastleSiegeTaxType.Store, 0).ConfigureAwait(false);
        await this.Siege.OpenHuntZoneAsync(assistant, true).ConfigureAwait(false);
        await this.Siege.OpenHuntZoneAsync(master, true).ConfigureAwait(false);
        await this.Siege.ShowTaxesAsync(assistant).ConfigureAwait(false);
        await this.Siege.ShowTaxesAsync(other).ConfigureAwait(false);
        await this.Siege.ShowHuntZoneGuardAsync(master).ConfigureAwait(false);
        await this.Siege.ShowHuntZoneGuardAsync(other).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[]
        {
            "siege tax Success Store 2", "new tax Store 2", "siege tax Failed ChaosMachine 4", "siege tax Success ChaosMachine 3", "new tax ChaosMachine 3", "siege tax Success HuntingZoneEntranceFee 300000",
            "hunt zone Success True", "hunt zone guard OwnerGuildMaster True 300000 300000 10000",
        }));
        Assert.That(assistantViews.TakeLog(), Is.EqualTo(new[] { "new tax Store 2", "new tax ChaosMachine 3", "siege tax NotAuthorized Store 0", "hunt zone NotAuthorized True", "siege taxes NotAuthorized 3 2 0" }));
        Assert.That(otherViews.TakeLog(), Is.EqualTo(new[]
        {
            "new tax Store 2", "new tax ChaosMachine 3", "siege tax NotAuthorized Store 0", "siege taxes NotAuthorized 3 2 0", "hunt zone guard Guest True 300000 300000 10000",
        }));
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That((data.TaxStore, data.TaxChaos, data.TaxHunt, data.IsHuntZoneEnabled), Is.EqualTo(((byte)2, (byte)3, 300_000, true)));

        // During the battle nobody can change something, and without an owner there is nothing to see.
        await this.GoToAsync(DayOfWeek.Saturday, "20:30").ConfigureAwait(false);
        views.TakeLog();
        await this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.Store, 1).ConfigureAwait(false);
        await this.Siege.OpenHuntZoneAsync(master, false).ConfigureAwait(false);
        await this.StoreAsync((x, _) => x.IsOccupied = false).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "20:31").ConfigureAwait(false);
        await this.Siege.ShowTaxesAsync(master).ConfigureAwait(false);
        await this.Siege.ShowHuntZoneGuardAsync(master).ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.Contains("siege", StringComparison.Ordinal) || x.StartsWith("hunt", StringComparison.Ordinal)), Is.EqualTo(new[] { "siege tax Failed Store 1", "hunt zone Failed False", "siege taxes Failed 0 0 0", "hunt zone guard Failed True 0 300000 10000" }));
    }

    /// <summary>Guests enter the hunting zone for money and only if it's open. The alliance of the owner enters for nothing.</summary>
    /// <param name="guild">The guild.</param>
    /// <param name="isPublic">Whether it's open.</param>
    /// <param name="money">The money of the player.</param>
    /// <param name="situation">What else is different.</param>
    /// <param name="left">The money which is left.</param>
    /// <param name="isInside">Whether the player gets in.</param>
    /// <returns>The task.</returns>
    [TestCase(0u, true, 60_000, "", 10_000, true)]
    [TestCase(0u, true, 40_000, "", 40_000, false)]
    [TestCase(0u, false, 60_000, "", 60_000, false)]
    [TestCase(2u, false, 60_000, "", 60_000, true)]
    [TestCase(0u, true, 60_000, "no guard", 60_000, false)]
    [TestCase(0u, true, 60_000, "other guard", 60_000, false)]
    [TestCase(0u, true, 60_000, "no owner", 60_000, false)]
    [TestCase(0u, true, 60_000, "other map", 60_000, false)]
    public async Task EnterHuntZoneAsync(uint guild, bool isPublic, int money, string situation, int left, bool isInside)
    {
        await this.StoreAsync((data, _) => (data.IsHuntZoneEnabled, data.IsOccupied) = (isPublic, situation != "no owner")).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:01").ConfigureAwait(false);
        var (player, views) = await this.ComeAsync("Hunter", guild, GuildPosition.NormalMember, money).ConfigureAwait(false);
        if (situation != "other map")
        {
            await GoAsync(player, this.Castle).ConfigureAwait(false);
        }

        if (situation != "no guard")
        {
            await TalkAsync(player, situation == "other guard" ? (short)219 : (short)220).ConfigureAwait(false);
        }

        await this.Siege.EnterHuntZoneAsync(player).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.One.EqualTo($"hunt zone entered {isInside}"));
        Assert.That((player.Money, player.CurrentMap?.Definition.Number == 31), Is.EqualTo((left, isInside)));
    }

    /// <summary>The structures are repaired for the price of the formula (RSS-23), by officers, and not during the battle.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RepairAsync()
    {
        await this.AddStructuresAsync((CastleSiegeRules.GateNumber, 1, 1_500_000, 2, 0, 2), (CastleSiegeRules.StatueNumber, 1, 2_000_000, 3, 2, 3)).ConfigureAwait(false);
        var (assistant, views) = await this.ComeAsync("Assistant", 1, GuildPosition.AssistantMaster, 25_999_999).ConfigureAwait(false);
        var (ally, allyViews) = await this.ComeAsync("Ally", 2).ConfigureAwait(false);
        await this.Siege.RepairStructureAsync(ally, 277, 1).ConfigureAwait(false);
        await this.Siege.ShowStructuresAsync(ally, 277).ConfigureAwait(false);
        Assert.That(allyViews.TakeLog(), Is.EqualTo(new[] { "structure repaired NotAuthorized 277/1 0/0", "structures" }));
        await this.Siege.RepairStructureAsync(assistant, 277, 1).ConfigureAwait(false);
        Assert.That(assistant.Money, Is.EqualTo(13_999_999));
        await this.Siege.RepairStructureAsync(assistant, 283, 1).ConfigureAwait(false);
        assistant.TryAddMoney(1);
        await this.Siege.RepairStructureAsync(assistant, 283, 1).ConfigureAwait(false);
        Assert.That(assistant.Money, Is.Zero);
        await this.Siege.RepairStructureAsync(assistant, 283, 1).ConfigureAwait(false);
        await this.Siege.RepairStructureAsync(assistant, 277, 2).ConfigureAwait(false);
        await this.Siege.RepairStructureAsync(assistant, 277, 9).ConfigureAwait(false);
        await this.Siege.ShowStructuresAsync(assistant, 277).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "20:30").ConfigureAwait(false);
        await this.Siege.RepairStructureAsync(assistant, 277, 1).ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("structure", StringComparison.Ordinal)), Is.EqualTo(new[]
        {
            "structure repaired Success 277/1 3500000/3500000", "structure repaired InsufficientMoney 283/1 2000000/5000000", "structure repaired Success 283/1 5000000/5000000",
            "structure repaired Failed 283/1 5000000/5000000", "structure repaired Failed 277/2 1900000/1900000", "structure repaired Failed 277/9 0/0",
            "structures 277/1 2+0 3500000/3500000 True, 277/2 0+0 1900000/1900000 True", "structure repaired Failed 277/1 0/0",
        }));
    }

    /// <summary>With the last bit of health a structure still stands: it can be repaired, but not bought. Without any it's the other way round.</summary>
    /// <param name="health">The health.</param>
    /// <param name="bought">The result of buying.</param>
    /// <param name="repaired">The result of repairing.</param>
    /// <returns>The task.</returns>
    [TestCase(1, "structure bought RequirementNotMet 277/1", "structure repaired Success 277/1 1900000/1900000")]
    [TestCase(0, "structure bought Success 277/1", "structure repaired Failed 277/1 0/1900000")]
    public async Task LastHealthAsync(int health, string bought, string repaired)
    {
        await this.AddStructuresAsync((CastleSiegeRules.GateNumber, 1, health, 0, 0, 0)).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1, money: 100_000_000).ConfigureAwait(false);
        if (health > 0)
        {
            await this.Siege.BuyStructureAsync(master, 277, 1).ConfigureAwait(false);
            await this.Siege.RepairStructureAsync(master, 277, 1).ConfigureAwait(false);
        }
        else
        {
            await this.Siege.RepairStructureAsync(master, 277, 1).ConfigureAwait(false);
            await this.Siege.BuyStructureAsync(master, 277, 1).ConfigureAwait(false);
        }

        Assert.That(views.TakeLog().Where(x => x.StartsWith("structure", StringComparison.Ordinal)), Is.EquivalentTo(new[] { bought, repaired }));
    }

    /// <summary>A gate which the host adds later isn't stored yet and counts as destroyed and without upgrades.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GatesWithoutStateAsync()
    {
        var (master, views) = await this.ComeAsync("Master", 1).ConfigureAwait(false);
        this.Settings.NpcDefinitions.Add(new Model.CastleSiegeNpcDefinition { Id = Guid.NewGuid(), MonsterDefinition = this.Settings.NpcDefinitions.First(x => x.MonsterDefinition?.Number == 277).MonsterDefinition, InstanceId = 3 });
        await this.Siege.ShowStructuresAsync(master, 277).ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("structure", StringComparison.Ordinal)), Is.EqualTo(new[] { "structures 277/1 0+0 1900000/1900000 True, 277/2 0+0 1900000/1900000 True, 277/3 0+0 0/1900000 False" }));
    }

    /// <summary>A destroyed structure is bought without its upgrades.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyAsync()
    {
        await this.AddStructuresAsync((CastleSiegeRules.GateNumber, 1, 0, 2, 0, 2), (CastleSiegeRules.GateNumber, 2, 0, 0, 0, 0), (CastleSiegeRules.StatueNumber, 1, 0, 0, 0, 0)).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1, money: 14_000_000).ConfigureAwait(false);
        await this.Siege.BuyStructureAsync(master, 277, 1).ConfigureAwait(false);
        await this.Siege.BuyStructureAsync(master, 277, 1).ConfigureAwait(false);
        await this.Siege.BuyStructureAsync(master, 277, 2).ConfigureAwait(false);
        await this.Siege.BuyStructureAsync(master, 283, 1).ConfigureAwait(false);
        await this.Siege.BuyStructureAsync(master, 283, 5).ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("structure", StringComparison.Ordinal)), Is.EqualTo(new[]
        {
            "structure bought Success 277/1", "structure bought RequirementNotMet 277/1", "structure bought InsufficientMoney 277/2", "structure bought Success 283/1", "structure bought Failed 283/5",
        }));
        Assert.That(master.Money, Is.Zero);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Select(x => (x.MonsterNumber, x.InstanceId, x.CurrentHp, x.DefenseLevel, x.LifeLevel)), Is.EquivalentTo(new[]
        {
            (CastleSiegeRules.GateNumber, (byte)1, 1_900_000, (byte)0, (byte)0), (CastleSiegeRules.GateNumber, (byte)2, 0, (byte)0, (byte)0), (CastleSiegeRules.StatueNumber, (byte)1, 1_500_000, (byte)0, (byte)0),
        }));
    }

    /// <summary>An upgrade costs jewels and money, and goes level by level.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpgradeAsync()
    {
        await this.AddStructuresAsync((CastleSiegeRules.GateNumber, 1, 1_000_000, 0, 0, 0), (CastleSiegeRules.StatueNumber, 1, 1_000_000, 0, 0, 0)).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1, money: 1500).ConfigureAwait(false);
        for (byte slot = 12; slot < 14; slot++)
        {
            var jewel = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 31, Width = 1, Height = 1, Durability = 1 });
            Assert.That(await master.Inventory!.AddItemAsync(slot, jewel).ConfigureAwait(false), Is.True);
        }

        views.TakeLog();
        foreach (var (number, instance, type, level) in new[]
        {
            (277u, 1u, CastleSiegeUpgradeType.Regen, 1), (277u, 1u, (CastleSiegeUpgradeType)255, 1), (277u, 1u, CastleSiegeUpgradeType.Defense, 2), (277u, 3u, CastleSiegeUpgradeType.Defense, 1),
            (277u, 1u, CastleSiegeUpgradeType.Life, 1), (283u, 1u, CastleSiegeUpgradeType.Regen, 1), (277u, 1u, CastleSiegeUpgradeType.Life, 2),
        })
        {
            await this.Siege.UpgradeStructureAsync(master, number, instance, type, (byte)level).ConfigureAwait(false);
        }

        master.TryAddMoney(2000);
        await this.Siege.UpgradeStructureAsync(master, 277, 1, CastleSiegeUpgradeType.Life, 2).ConfigureAwait(false);
        master.TryRemoveMoney(2000);

        Assert.That(views.TakeLog().Where(x => x.StartsWith("structure", StringComparison.Ordinal)), Is.EqualTo(new[]
        {
            "structure upgraded InvalidUpgradeType 277/1 Regen 1", "structure upgraded InvalidUpgradeType 277/1 255 1", "structure upgraded InvalidUpgradeValue 277/1 Defense 2",
            "structure upgraded NpcNotFound 277/3 Defense 1", "structure upgraded Success 277/1 Life 1", "structure upgraded InsufficientMoney 283/1 Regen 1", "structure upgraded InsufficientMoney 277/1 Life 2",
            "structure upgraded RequirementNotMet 277/1 Life 2",
        }));
        Assert.That((master.Money, master.Inventory!.Items.Count()), Is.EqualTo((500, 1)));
        var gate = (await this.LoadAsync().ConfigureAwait(false)).NpcStates.Single(x => x is { MonsterNumber: 277, InstanceId: 1 });
        Assert.That((gate.LifeLevel, gate.DefenseLevel, gate.CurrentHp), Is.EqualTo(((byte)1, (byte)0, 1_600_000)));
    }

    /// <summary>Jewels on a stack count one by one, and the rest stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpgradeWithStackAsync()
    {
        // Even the last bit of health is enough.
        var saves = this.WatchSaves();
        await this.AddStructuresAsync((CastleSiegeRules.GateNumber, 1, 1, 1, 0, 0)).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", 1, money: 5000).ConfigureAwait(false);
        var kind = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 31, Width = 1, Height = 1, Durability = 10 };
        foreach (var (slot, pieces) in new[] { ((byte)12, 1), ((byte)13, 5) })
        {
            var stack = ModelBuilder.Item(kind);
            stack.Durability = pieces;
            Assert.That(await master.Inventory!.AddItemAsync(slot, stack).ConfigureAwait(false), Is.True);
        }

        // The second stack can't be stored, so the first one comes back, too.
        views.TakeLog();
        var count = 0;
        saves.Saving = () => saves.IsFailing = ++count == 2;
        await this.Siege.UpgradeStructureAsync(master, 277, 1, CastleSiegeUpgradeType.Defense, 2).ConfigureAwait(false);
        Assert.That(master.Inventory!.Items.Select(x => (x.ItemSlot, x.Durability)).Order(), Is.EqualTo(new[] { ((byte)12, 1.0), ((byte)13, 5.0) }));
        Assert.That(master.Money, Is.EqualTo(5000));
        Assert.That(TakeItemLog(), Is.EqualTo(new[] { "removed 12", "new 12 x1" }));
        (saves.Saving, saves.IsFailing) = (null, false);

        await this.Siege.UpgradeStructureAsync(master, 277, 1, CastleSiegeUpgradeType.Defense, 2).ConfigureAwait(false);
        Assert.That(TakeItemLog(), Is.EqualTo(new[] { "removed 12", "durability 4" }));
        Assert.That(master.Inventory!.Items.Select(x => (x.ItemSlot, x.Durability)), Is.EqualTo(new[] { ((byte)13, 4.0) }));
        Assert.That(master.Money, Is.EqualTo(3000));
        await this.Siege.UpgradeStructureAsync(master, 277, 1, CastleSiegeUpgradeType.Defense, 3).ConfigureAwait(false);
        Assert.That((master.Inventory.Items.Single().Durability, master.Money), Is.EqualTo((1.0, 0)));

        string[] TakeItemLog() => [.. views.TakeLog().Where(x => x.StartsWith("removed", StringComparison.Ordinal) || x.StartsWith("new 1", StringComparison.Ordinal) || x.StartsWith("durability", StringComparison.Ordinal))];
    }

    /// <summary>If the castle can't be stored, nothing changes, and everything which was paid for an upgrade comes back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleIsNotStoredAsync()
    {
        await this.AddStructuresAsync((CastleSiegeRules.GateNumber, 1, 1, 1, 0, 0)).ConfigureAwait(false);
        var saves = this.WatchSaves();
        saves.HasTypedContexts = true;
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "12:01").ConfigureAwait(false);
        var (master, _) = await this.ComeAsync("Master", 1, money: 5000).ConfigureAwait(false);
        var (other, _) = await this.ComeAsync("Other", 3).ConfigureAwait(false);
        var kind = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 31, Width = 1, Height = 1, Durability = 10 };
        foreach (var (slot, pieces) in new[] { ((byte)12, 1), ((byte)13, 5) })
        {
            var stack = ModelBuilder.Item(kind);
            stack.Durability = pieces;
            Assert.That(await master.Inventory!.AddItemAsync(slot, stack).ConfigureAwait(false), Is.True);
        }

        // Both stacks and the player are stored before the castle.
        var count = 0;
        saves.Saving = () => saves.IsFailing = ++count == 4;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await this.Siege.UpgradeStructureAsync(master, 277, 1, CastleSiegeUpgradeType.Defense, 2).ConfigureAwait(false));
        Assert.That(master.Inventory!.Items.Select(x => (x.ItemSlot, x.Durability)).Order(), Is.EqualTo(new[] { ((byte)12, 1.0), ((byte)13, 5.0) }));
        Assert.That(master.Money, Is.EqualTo(5000));

        (saves.Saving, saves.IsFailing) = (null, true);
        await TalkAsync(other, Guardsman).ConfigureAwait(false);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await this.Siege.ChangeTaxAsync(master, CastleSiegeTaxType.Store, 2).ConfigureAwait(false));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await this.Siege.RegisterAsync(other).ConfigureAwait(false));
    }

    private async Task AddStructuresAsync(params (short Number, int Instance, int Health, int Defense, int Regeneration, int Life)[] structures)
    {
        await this.StoreAsync((data, context) =>
        {
            foreach (var (number, instance, health, defense, regeneration, life) in structures)
            {
                if (data.NpcStates.FirstOrDefault(x => x.MonsterNumber == number && x.InstanceId == instance) is not { } state)
                {
                    state = context.CreateNew<CastleSiegeNpcState>();
                    data.NpcStates.Add(state);
                }

                (state.MonsterNumber, state.InstanceId, state.CurrentHp, state.DefenseLevel, state.RegenLevel, state.LifeLevel) = (number, (byte)instance, health, (byte)defense, (byte)regeneration, (byte)life);
            }
        }).ConfigureAwait(false);

        // The siege reads them when it begins.
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00").ConfigureAwait(false);
    }
}
