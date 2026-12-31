// <copyright file="Wave2Data110UpdatePlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;

/// <summary>Tests for <see cref="Wave2Data110UpdatePlugIn"/> (R35).</summary>
[TestFixture]
public class Wave2Data110UpdatePlugInTests
{
    [Test]
    public async Task ApplyUpdate_UpdatesBossChances_RemovesHarmonyFromSockets_AndAddsS9WingOptions()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var bossDesc = BossDropsCatalog.Bosses.First(b => b.Monster == 275).Description;
        var kundun = context.CreateNew<MonsterDefinition>();
        kundun.Number = 275;
        var kundunGroup = context.CreateNew<DropItemGroup>();
        kundunGroup.Description = bossDesc;
        kundunGroup.Chance = 0.8;
        kundun.DropItemGroups.Add(kundunGroup);
        config.Monsters.Add(kundun);

        // Customized boss chance should NOT be overwritten.
        var erohimDesc = BossDropsCatalog.Bosses.First(b => b.Monster == 295).Description;
        var erohim = context.CreateNew<MonsterDefinition>();
        erohim.Number = 295;
        var erohimGroup = context.CreateNew<DropItemGroup>();
        erohimGroup.Description = erohimDesc;
        erohimGroup.Chance = 0.42;
        erohim.DropItemGroups.Add(erohimGroup);
        config.Monsters.Add(erohim);

        var harmonyType = context.CreateNew<ItemOptionType>();
        harmonyType.Id = ItemOptionTypes.HarmonyOption.Id;
        var wingType = context.CreateNew<ItemOptionType>();
        wingType.Id = ItemOptionTypes.Wing.Id;
        var optType = context.CreateNew<ItemOptionType>();
        optType.Id = ItemOptionTypes.Option.Id;

        var harmonyDef = context.CreateNew<ItemOptionDefinition>();
        var harmonyOpt = context.CreateNew<IncreasableItemOption>();
        harmonyOpt.OptionType = harmonyType;
        harmonyDef.PossibleOptions.Add(harmonyOpt);
        config.ItemOptions.Add(harmonyDef);

        var wing3Def = context.CreateNew<ItemOptionDefinition>();
        wing3Def.Name = "3rd Wing";
        var wingOpt = context.CreateNew<IncreasableItemOption>();
        wingOpt.OptionType = wingType;
        wing3Def.PossibleOptions.Add(wingOpt);
        config.ItemOptions.Add(wing3Def);

        var ruinDef = context.CreateNew<ItemOptionDefinition>();
        ruinDef.Name = "Ruin";
        var ruinOpt = context.CreateNew<IncreasableItemOption>();
        ruinOpt.OptionType = optType;
        ruinDef.PossibleOptions.Add(ruinOpt);
        config.ItemOptions.Add(ruinDef);

        var socketSword = context.CreateNew<ItemDefinition>();
        socketSword.MaximumSockets = 3;
        socketSword.PossibleItemOptions.Add(harmonyDef);
        config.Items.Add(socketSword);

        var nonSocketSword = context.CreateNew<ItemDefinition>();
        nonSocketSword.MaximumSockets = 0;
        nonSocketSword.PossibleItemOptions.Add(harmonyDef);
        config.Items.Add(nonSocketSword);

        var s9Wing = context.CreateNew<ItemDefinition>();
        s9Wing.Group = 12;
        s9Wing.Number = 266;
        config.Items.Add(s9Wing);

        var plugIn = new Wave2Data110UpdatePlugIn();
        Assert.That(plugIn.IsMandatory, Is.True);
        Assert.That(plugIn.RunsOnNewDatabase, Is.False);

        await plugIn.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(kundunGroup.Chance, Is.EqualTo(1.0).Within(1e-6));
        Assert.That(erohimGroup.Chance, Is.EqualTo(0.42).Within(1e-6));
        Assert.That(socketSword.PossibleItemOptions, Does.Not.Contain(harmonyDef));
        Assert.That(nonSocketSword.PossibleItemOptions, Contains.Item(harmonyDef));
        Assert.That(s9Wing.PossibleItemOptions, Contains.Item(wing3Def));
        Assert.That(s9Wing.PossibleItemOptions, Contains.Item(ruinDef));

        // Running a second time changes nothing.
        await plugIn.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(kundunGroup.Chance, Is.EqualTo(1.0).Within(1e-6));
        Assert.That(s9Wing.PossibleItemOptions, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ApplyUpdate_SkipsWingWithExistingOptionOfSameType_AndPreservesExistingBagItemHarmony()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var harmonyType = context.CreateNew<ItemOptionType>();
        harmonyType.Id = ItemOptionTypes.HarmonyOption.Id;
        var wingType = context.CreateNew<ItemOptionType>();
        wingType.Id = ItemOptionTypes.Wing.Id;

        var harmonyDef = context.CreateNew<ItemOptionDefinition>();
        var harmonyOpt = context.CreateNew<IncreasableItemOption>();
        harmonyOpt.OptionType = harmonyType;
        harmonyDef.PossibleOptions.Add(harmonyOpt);
        config.ItemOptions.Add(harmonyDef);

        var defaultWingDef = context.CreateNew<ItemOptionDefinition>();
        var defaultWingOpt = context.CreateNew<IncreasableItemOption>();
        defaultWingOpt.OptionType = wingType;
        defaultWingDef.PossibleOptions.Add(defaultWingOpt);
        config.ItemOptions.Add(defaultWingDef);

        var customWingDef = context.CreateNew<ItemOptionDefinition>();
        var customWingOpt = context.CreateNew<IncreasableItemOption>();
        customWingOpt.OptionType = wingType;
        customWingDef.PossibleOptions.Add(customWingOpt);
        config.ItemOptions.Add(customWingDef);

        var s9Wing = context.CreateNew<ItemDefinition>();
        s9Wing.Group = 12;
        s9Wing.Number = 263;
        s9Wing.PossibleItemOptions.Add(customWingDef);
        config.Items.Add(s9Wing);

        var socketSword = context.CreateNew<ItemDefinition>();
        socketSword.MaximumSockets = 3;
        socketSword.PossibleItemOptions.Add(harmonyDef);
        config.Items.Add(socketSword);

        // Existing player bag item already carrying a Harmony option.
        var playerBagItem = context.CreateNew<HNMO.DataModel.Entities.Item>();
        playerBagItem.Definition = socketSword;
        var link = context.CreateNew<HNMO.DataModel.Entities.ItemOptionLink>();
        link.ItemOption = harmonyOpt;
        link.Level = 1;
        playerBagItem.ItemOptions.Add(link);

        var plugIn = new Wave2Data110UpdatePlugIn();
        await plugIn.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        // Wing keeps its existing custom wing-type option and does NOT get a duplicate wing option.
        Assert.That(s9Wing.PossibleItemOptions, Has.Count.EqualTo(1));
        Assert.That(s9Wing.PossibleItemOptions.Single(), Is.SameAs(customWingDef));

        // Existing player bag item retains its Harmony option link and ItemOptionDefinition remains in config.
        Assert.That(config.ItemOptions, Contains.Item(harmonyDef));
        Assert.That(playerBagItem.ItemOptions, Has.Count.EqualTo(1));
        Assert.That(playerBagItem.ItemOptions.Single().ItemOption, Is.SameAs(harmonyOpt));
    }
}
