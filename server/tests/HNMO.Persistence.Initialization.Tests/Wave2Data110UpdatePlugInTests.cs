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

        var defenceOptDef = context.CreateNew<ItemOptionDefinition>();
        defenceOptDef.Name = "Defense";
        var defenceOpt = context.CreateNew<IncreasableItemOption>();
        defenceOpt.OptionType = optType;
        defenceOptDef.PossibleOptions.Add(defenceOpt);
        config.ItemOptions.Add(defenceOptDef);

        var ruinDef = context.CreateNew<ItemOptionDefinition>();
        ruinDef.Name = HNMO.Interfaces.LocalizedString.FromResource(() => HNMO.Persistence.Initialization.Properties.ItemOptionNames.WingOfRuinOptions);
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

    [Test]
    public async Task ApplyUpdate_UpgradesConquerorBaseValuesUnlessCustomized_AndLeavesWingAloneWhenSourceKeyMissing()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var optType = context.CreateNew<ItemOptionType>();
        optType.Id = ItemOptionTypes.Option.Id;
        var defenceOptDef = context.CreateNew<ItemOptionDefinition>();
        defenceOptDef.Name = "Defense";
        var defenceOpt = context.CreateNew<IncreasableItemOption>();
        defenceOpt.OptionType = optType;
        defenceOptDef.PossibleOptions.Add(defenceOpt);
        config.ItemOptions.Add(defenceOptDef);

        var dmgAttr = context.CreateNew<HNMO.AttributeSystem.AttributeDefinition>();
        dmgAttr.Id = HNMO.GameLogic.Attributes.Stats.AttackDamageIncrease.Id;
        var absAttr = context.CreateNew<HNMO.AttributeSystem.AttributeDefinition>();
        absAttr.Id = HNMO.GameLogic.Attributes.Stats.DamageReceiveDecrement.Id;

        var conqueror = context.CreateNew<ItemDefinition>();
        conqueror.Group = 12;
        conqueror.Number = 266;
        var dmgPower = context.CreateNew<ItemBasePowerUpDefinition>();
        dmgPower.TargetAttribute = dmgAttr;
        dmgPower.BaseValue = 1.32f;
        var absPower = context.CreateNew<ItemBasePowerUpDefinition>();
        absPower.TargetAttribute = absAttr;
        absPower.BaseValue = 0.75f;
        conqueror.BasePowerUpAttributes.Add(dmgPower);
        conqueror.BasePowerUpAttributes.Add(absPower);
        config.Items.Add(conqueror);

        // Customized wing should NOT be overwritten.
        var customWing = context.CreateNew<ItemDefinition>();
        customWing.Group = 12;
        customWing.Number = 267;
        var customDmg = context.CreateNew<ItemBasePowerUpDefinition>();
        customDmg.TargetAttribute = dmgAttr;
        customDmg.BaseValue = 1.50f;
        customWing.BasePowerUpAttributes.Add(customDmg);
        config.Items.Add(customWing);

        var plugIn = new Wave2Data110UpdatePlugIn();
        await plugIn.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        // Without SourceKey, defenceOptDef is NOT attached.
        Assert.That(conqueror.PossibleItemOptions, Does.Not.Contain(defenceOptDef));
        // Standard 2nd-wing values upgraded to 3rd-wing 39/39.
        Assert.That(dmgPower.BaseValue, Is.EqualTo(1.39f).Within(1e-4f));
        Assert.That(absPower.BaseValue, Is.EqualTo(0.61f).Within(1e-4f));
        // Customized value untouched.
        Assert.That(customDmg.BaseValue, Is.EqualTo(1.50f).Within(1e-4f));
    }

    [Test]
    public async Task NewDatabase_Season6AndSeason9_HaveNoHarmonyOnSocketedItems_AndMatchUpdated109()
    {
        var s6Provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(s6Provider, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var s6Ctx = s6Provider.CreateNewContext();
        var s6Config = (await s6Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var s6SocketWithHarmony = s6Config.Items
            .Where(i => i.MaximumSockets > 0 && i.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.HarmonyOption)))
            .ToList();
        Assert.That(s6SocketWithHarmony, Is.Empty);

        // Apply Season 9 update on top of S6 -> S9 socketed items must also have 0 Harmony options.
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(s6Ctx, s6Config).ConfigureAwait(false);
        var s9SocketWithHarmony = s6Config.Items
            .Where(i => i.MaximumSockets > 0 && i.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.HarmonyOption)))
            .ToList();
        Assert.That(s9SocketWithHarmony, Is.Empty);

        // Compare S9 wing 12/266 options & base values between new DB and an updated 1.0.9 DB.
        var newWing266 = s6Config.Items.First(i => i.Group == 12 && i.Number == 266);
        var newDmg = newWing266.BasePowerUpAttributes.First(p => p.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.AttackDamageIncrease.Id).BaseValue;
        var newAbs = newWing266.BasePowerUpAttributes.First(p => p.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.DamageReceiveDecrement.Id).BaseValue;

        // Simulate 1.0.9 DB: 2nd-wing values + missing options + Harmony on socketed armor.
        var oldSocketArmor = s6Config.Items.First(i => i.MaximumSockets > 0 && i.Group >= 7 && i.Group <= 11);
        var harmonyDef = s6Config.ItemOptions.First(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.HarmonyOption));
        oldSocketArmor.PossibleItemOptions.Add(harmonyDef);
        newWing266.PossibleItemOptions.Clear();
        newWing266.BasePowerUpAttributes.First(p => p.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.AttackDamageIncrease.Id).BaseValue = 1.32f;
        newWing266.BasePowerUpAttributes.First(p => p.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.DamageReceiveDecrement.Id).BaseValue = 0.75f;

        await new Wave2Data110UpdatePlugIn().ApplyUpdateAsync(s6Ctx, s6Config).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(oldSocketArmor.PossibleItemOptions, Does.Not.Contain(harmonyDef));
            Assert.That(newWing266.BasePowerUpAttributes.First(p => p.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.AttackDamageIncrease.Id).BaseValue, Is.EqualTo(newDmg).Within(1e-4f));
            Assert.That(newWing266.BasePowerUpAttributes.First(p => p.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.DamageReceiveDecrement.Id).BaseValue, Is.EqualTo(newAbs).Within(1e-4f));
            Assert.That(newWing266.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Wing)), Is.True);
            Assert.That(newWing266.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Option)), Is.True);
        });
    }
}
