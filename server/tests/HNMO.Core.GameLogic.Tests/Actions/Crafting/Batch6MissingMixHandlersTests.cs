// <copyright file="Batch6MissingMixHandlersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the 5 missing 1.0.9 Chaos mix handlers.</summary>
[TestFixture]
internal class Batch6MissingMixHandlersTests : CraftingTestBase
{
    private const uint OwnerGuildNumber = 42;
    private const uint OtherGuildNumber = 99;

    /// <summary>Lord's Mix refuses when disabled, unoccupied, or used by a non-owner guild.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LordsMixGuardsAsync()
    {
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        var input = this.Known(14, 13);
        var output = this.Known(12, 15);
        this.Require(input);
        this.Give(output);
        await this.PutAsync(0, input).ConfigureAwait(false);

        var handler = new LordsMixCrafting(this.Settings);

        // Disabled by default
        this.World.Configuration.CastleSiegeConfiguration = new Model.CastleSiegeConfiguration { Id = Guid.NewGuid(), LordsMixEnabled = false };
        Assert.That((await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));

        // Enabled but castle unoccupied
        var ownerGuildId = Guid.NewGuid();
        this.World.Configuration.CastleSiegeConfiguration = new Model.CastleSiegeConfiguration { Id = Guid.NewGuid(), LordsMixEnabled = true, LordsMixLimit = 2, LordsMixLimitPeriod = LordsMixLimitPeriod.Day };
        Assert.That((await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));

        // Occupied, but player is in a different guild
        await this.SeedCastleSiegeDataAsync(ownerGuildId, 0, null).ConfigureAwait(false);
        this.Player.GuildStatus = new GuildMemberStatus(OtherGuildNumber, GuildPosition.GuildMaster);
        Assert.That((await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));
    }

    /// <summary>Lord's Mix enforces Day and SiegeCycle limits, increments on success/failure, and resets after period expiry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LordsMixLimitAndPeriodResetAsync()
    {
        var ownerGuildId = Guid.NewGuid();
        this.World.Servers.Answers["GetPersistentGuildIdAsync"] = x => (uint)x[0]! == OwnerGuildNumber ? ownerGuildId : null;
        var now = this.World.Clock.UtcNow;
        this.World.Configuration.CastleSiegeConfiguration = new Model.CastleSiegeConfiguration
        {
            Id = Guid.NewGuid(),
            LordsMixEnabled = true,
            LordsMixLimit = 1,
            LordsMixLimitPeriod = LordsMixLimitPeriod.Day,
        };

        this.Settings.ResultItemSelect = ResultItemSelection.All;
        var input = this.Known(14, 13);
        var output = this.Known(12, 15);
        this.Require(input);
        this.Give(output);
        await this.PutAsync(0, input).ConfigureAwait(false);

        await this.SeedCastleSiegeDataAsync(ownerGuildId, 0, null).ConfigureAwait(false);
        this.Player.GuildStatus = new GuildMemberStatus(OwnerGuildNumber, GuildPosition.GuildMaster);

        IItemCraftingHandler handler = new LordsMixCrafting(this.Settings);
        var first = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(first.Result, Is.EqualTo(CraftingResult.Success));
        Assert.That(first.Item?.Definition, Is.EqualTo(output));

        // Second attempt same day is blocked by limit = 1
        await this.ClearWindowAsync().ConfigureAwait(false);
        await this.PutAsync(0, input).ConfigureAwait(false);
        var blocked = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(blocked.Result, Is.EqualTo(CraftingResult.IncorrectMixItems));

        // Next day resets the counter
        this.World.Clock.Advance(TimeSpan.FromDays(1).TotalMilliseconds);
        var reset = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(reset.Result, Is.EqualTo(CraftingResult.Success));

        // Verify SiegeCycle expiry helper
        Assert.That(LordsMixCrafting.IsPeriodExpired(now, now.AddDays(6), LordsMixLimitPeriod.SiegeCycle), Is.False);
        Assert.That(LordsMixCrafting.IsPeriodExpired(now, now.AddDays(7), LordsMixLimitPeriod.SiegeCycle), Is.True);
        Assert.That(LordsMixCrafting.IsPeriodExpired(null, now, LordsMixLimitPeriod.Day), Is.True);
    }

    /// <summary>Chaos Card uses 0 Zen, selects configured weighted rewards, and forces level 0 + skill when excellent options roll.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosCardConfiguredRewardAndSectionSelectionAsync()
    {
        // Weighted section selection (11 sections)
        Assert.That(ChaosCardCrafting.Sections, Has.Count.EqualTo(11));
        var pickZero = ChaosCardCrafting.SelectSection(ChaosCardCrafting.Sections, new ScriptedRandomSource(0));
        var pickHigh = ChaosCardCrafting.SelectSection(ChaosCardCrafting.Sections, new ScriptedRandomSource(160_000));
        Assert.That(pickZero?.Index, Is.EqualTo(0));
        Assert.That(pickHigh?.Index, Is.EqualTo(1));

        // Configured reward with weighted level + forced level 0 and skill on excellent option
        await this.OpenAsync(
            0,      // pick result item 0
            0.9,    // weighted level table -> level 9
            0.9,    // weighted exc count table -> 1 option
            1,      // exc option count NextInt(1, 2) -> 1
            0).ConfigureAwait(false); // pick first exc option

        var card = this.Known(14, 54);
        var reward = this.Known(0, 14, 0);
        reward.MaximumItemLevel = 15;
        reward.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 1 };
        var excGroup = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
        var excOpt = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Excellent, Number = 1 };
        excGroup.PossibleOptions.Add(excOpt);
        reward.PossibleItemOptions.Add(excGroup);

        var levelTable = new Model.WeightedValueTable { Id = Guid.NewGuid(), Name = "lvl", Description = "lvl" };
        levelTable.Values.Add(new Model.WeightedValue { Id = Guid.NewGuid(), Value = 3, Weight = 1 });
        levelTable.Values.Add(new Model.WeightedValue { Id = Guid.NewGuid(), Value = 9, Weight = 3 });
        var excTable = new Model.WeightedValueTable { Id = Guid.NewGuid(), Name = "exc", Description = "exc" };
        excTable.Values.Add(new Model.WeightedValue { Id = Guid.NewGuid(), Value = 1, Weight = 1 });

        this.Settings.ResultItemLevelTable = levelTable;
        this.Settings.ResultItemExcellentOptionCountTable = excTable;
        this.Require(card);
        this.Give(reward);
        await this.PutAsync(0, card).ConfigureAwait(false);

        this.Player.SelectedCharacter!.Inventory!.Money = 123_456;
        var handler = new ChaosCardCrafting(this.Settings);
        var (result, item) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(CraftingResult.Success));
        Assert.That(this.Player.Money, Is.EqualTo(123_456)); // 0 Zen cost
        Assert.That(item?.Definition, Is.EqualTo(reward));
        Assert.That(item?.Level, Is.EqualTo(0)); // forced level 0 when excellent rolled
        Assert.That(item?.HasSkill, Is.True); // forced skill when excellent rolled
        Assert.That(item?.ItemOptions.Any(x => x.ItemOption?.OptionType?.Id == ItemOptionTypes.Excellent.Id), Is.True);
    }

    /// <summary>Lucky Item Ticket Exchange picks the class-qualified item with fewest classes then lowest number.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyItemTicketExchangeMatchesClassAndOrderAsync()
    {
        var ticket = this.Known(13, 135);
        var playerClass = this.Player.SelectedCharacter!.CharacterClass!;
        var otherClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = 99 };

        var shared = this.Known(7, 50, 2);
        shared.QualifiedCharacters.Add(playerClass);
        shared.QualifiedCharacters.Add(otherClass);

        var exactHigher = this.Known(7, 60, 2);
        exactHigher.QualifiedCharacters.Add(playerClass);

        var exactLower = this.Known(7, 55, 2);
        exactLower.QualifiedCharacters.Add(playerClass);

        this.Require(ticket);
        this.Give(shared);
        this.Give(exactHigher);
        this.Give(exactLower);
        await this.PutAsync(0, ticket).ConfigureAwait(false);

        var handler = new LuckyItemTicketExchangeCrafting(this.Settings);
        var (result, item) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(CraftingResult.Success));
        Assert.That(item?.Definition, Is.EqualTo(exactLower));
        Assert.That(item?.Durability, Is.EqualTo(this.Player.GameContext.ItemPrices.GetMaximumDurability(item!)));

        // Non-matching class is refused
        await this.ClearWindowAsync().ConfigureAwait(false);
        this.Settings.ResultItems.Clear();
        var wrongClassItem = this.Known(7, 70, 2);
        wrongClassItem.QualifiedCharacters.Clear();
        wrongClassItem.QualifiedCharacters.Add(otherClass);
        this.Give(wrongClassItem);
        await this.PutAsync(0, ticket).ConfigureAwait(false);
        Assert.That((await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));
    }

    /// <summary>Lucky Item Refining succeeds for valid items and refuses items with zero durability.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyItemRefiningValidatesDurabilityAsync()
    {
        await this.OpenAsync(0).ConfigureAwait(false);
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        var luckyArmor = this.Known(7, 62, 2);
        var jewel = this.Known(14, 16);
        this.Require(luckyArmor);
        this.Give(jewel);

        var handler = new LuckyItemRefiningCrafting(this.Settings);

        await this.PutAsync(0, luckyArmor, durability: 0).ConfigureAwait(false);
        Assert.That((await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));

        await this.ClearWindowAsync().ConfigureAwait(false);
        await this.PutAsync(0, luckyArmor, durability: 50).ConfigureAwait(false);
        var (result, item) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(CraftingResult.Success));
        Assert.That(item?.Definition, Is.EqualTo(jewel));
    }

    /// <summary>Socket Weapon Crafting maps combination notes, uses weighted socket tables, and requires a mounted seed sphere.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SocketWeaponUsesWeightedTableAndValidatesMountedSphereAsync()
    {
        Assert.That(SocketWeaponCrafting.MixNumber, Is.EqualTo(57));
        Assert.That(SocketWeaponCrafting.NoteToWeaponMap[191], Is.EqualTo(((byte)0, (short)29)));

        var socketDef = this.Known(0, 20, 0);
        socketDef.MaximumSockets = 5;
        var seedSphereDef = this.Known(12, 100);
        var noteDef = this.Known(14, 191);
        var weaponDef = this.Known(0, 29, 0);
        weaponDef.MaximumSockets = 5;
        weaponDef.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 2 };

        var socketTable = new Model.WeightedValueTable { Id = Guid.NewGuid(), Name = "sock", Description = "sock" };
        socketTable.Values.Add(new Model.WeightedValue { Id = Guid.NewGuid(), Value = 2, Weight = 1 });
        socketTable.Values.Add(new Model.WeightedValue { Id = Guid.NewGuid(), Value = 5, Weight = 4 });
        this.Settings.ResultItemSocketCountTable = socketTable;
        this.Settings.Money = 1_000_000;

        this.Require(socketDef, x => x.Reference = SocketWeaponCrafting.SocketItemReference);
        this.Require(seedSphereDef, x => x.Reference = SocketWeaponCrafting.SeedSphereReference);
        this.Require(noteDef, x => x.Reference = SocketWeaponCrafting.CreationNoteReference);

        // Unmounted socket item is refused
        var unmounted = await this.PutAsync(0, socketDef).ConfigureAwait(false);
        unmounted.SocketCount = 3;
        await this.PutAsync(1, seedSphereDef).ConfigureAwait(false);
        await this.PutAsync(2, noteDef).ConfigureAwait(false);

        var handler = new SocketWeaponCrafting(this.Settings);
        Assert.That((await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.LackingMixItems));

        // Mount a seed sphere option in slot 0 and run with deterministic RNG
        await this.OpenAsync(
            0.1,    // skill NextRandomBool(0.50) -> true
            0.5).ConfigureAwait(false); // weighted socket count table (roll 0.5 * 5 = 2.5 >= 1) -> 5 sockets

        this.Player.SelectedCharacter!.Inventory!.Money = 2_000_000;
        var mounted = await this.PutAsync(0, socketDef).ConfigureAwait(false);
        mounted.SocketCount = 3;
        var socketOpt = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.SocketOption };
        mounted.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = socketOpt, Index = 0, Level = 1 });
        await this.PutAsync(1, seedSphereDef).ConfigureAwait(false);
        await this.PutAsync(2, noteDef).ConfigureAwait(false);

        var (result, item) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(CraftingResult.Success));
        Assert.That(this.Player.Money, Is.EqualTo(1_000_000));
        Assert.That(item?.Definition, Is.EqualTo(weaponDef));
        Assert.That(item?.HasSkill, Is.True);
        Assert.That(item?.SocketCount, Is.EqualTo(5));
    }

    private async ValueTask SeedCastleSiegeDataAsync(Guid ownerGuildId, int count, DateTime? countDateUtc)
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.World.Configuration);
        var data = (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault() ?? context.CreateNew<CastleSiegeData>();
        data.IsOccupied = true;
        data.OwnerGuildId = ownerGuildId;
        data.LordsMixCount = count;
        data.LordsMixCountDate = countDateUtc;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task ClearWindowAsync()
    {
        foreach (var item in this.Window.Items.ToList())
        {
            await this.Window.RemoveItemAsync(item).ConfigureAwait(false);
        }
    }
}
