// <copyright file="SeasonNineRingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameServer.RemoteView;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies the Season 9 transformation and decoration rings (13/77, 13/163, 13/164, 13/165, 13/169)
/// with and without a pet, mutual exclusion of two transformation rings, and that 13/78 stays inactive.
/// </summary>
[TestFixture]
public class SeasonNineRingsTests
{
    private const byte PetSlot = 8;
    private const byte LeftRingSlot = 10;
    private const byte RightRingSlot = 11;
    private const byte FirstBagSlot = 12;
    private const byte SecondBagSlot = 13;

    /// <summary>
    /// Verifies Brown Panda Ring (13/77): +30% EXP alone (+50% zen, +30 dmg/curse, skin 646),
    /// +65% total EXP when worn with Pet Panda (13/80), and cannot be worn with a second transformation ring.
    /// </summary>
    [Test]
    public async Task BrownPandaRing_ValuesWithAndWithoutPet_AndBlocksSecondTransformationRingAsync()
    {
        var (player, config, context) = await CreateSeasonNinePlayerAsync().ConfigureAwait(false);
        using var _ = context;

        var baseExp = player.Attributes![Stats.BonusExperienceRate];
        var baseMoney = player.Attributes[Stats.MoneyAmountRate];
        var baseDmg = player.Attributes[Stats.BaseDamageBonus];
        var baseCurse = player.Attributes[Stats.CurseBaseDmg];

        var ring = CreateItem(config, 13, 77, FirstBagSlot);
        Assert.That(ring.ItemOptions, Is.Empty, "Brown Panda Ring should not carry a hidden item option.");
        Assert.That(ring.Definition!.PossibleItemOptions, Is.Empty);
        var serialized = new byte[12];
        new ItemSerializer().SerializeItem(serialized, ring);
        Assert.That(serialized[1] & 0b11, Is.Zero);
        Assert.That(serialized[3] & 0x70, Is.Zero);

        // Measure kill EXP before equipping anything, with ring alone (+30%), and with ring + Pet Panda (+65%).
        if (player.Attributes[Stats.ExperienceRate] <= 0f)
        {
            player.Attributes.GetComposableAttribute(Stats.ExperienceRate)!.AddElement(new SimpleElement(1f, AggregateType.AddRaw));
        }

        if (player.Attributes[Stats.TotalLevel] <= 0f)
        {
            player.Attributes.GetComposableAttribute(Stats.TotalLevel)!.AddElement(new SimpleElement(50f, AggregateType.AddRaw));
        }

        player.Attributes.GetComposableAttribute(Stats.RandomExperienceMinMultiplier)!.AddElement(new SimpleElement(1f - player.Attributes[Stats.RandomExperienceMinMultiplier], AggregateType.AddRaw));
        player.Attributes.GetComposableAttribute(Stats.RandomExperienceMaxMultiplier)!.AddElement(new SimpleElement(1f - player.Attributes[Stats.RandomExperienceMaxMultiplier], AggregateType.AddRaw));
        var monsterAttrs = new AttributeSystem([new StatAttribute(Stats.Level, 50f)], Array.Empty<IAttribute>(), Array.Empty<AttributeRelationship>());
        var monster = new Mock<IAttackable>();
        monster.SetupGet(m => m.Attributes).Returns(monsterAttrs);
        var expCalc = new PlayerExperience(player);
        var baseKillExp = await expCalc.CalculateAfterKillAsync(monster.Object).ConfigureAwait(false);
        Assert.That(baseKillExp, Is.GreaterThan(0));

        await player.Inventory!.AddItemAsync(FirstBagSlot, ring).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, LeftRingSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(LeftRingSlot), Is.SameAs(ring));
        Assert.That(player.Attributes[Stats.TransformationSkin], Is.EqualTo(646f));
        Assert.That(player.Attributes[Stats.MoneyAmountRate], Is.EqualTo(baseMoney * 1.5f).Within(0.001f));
        Assert.That(player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDmg + 30f).Within(0.001f));
        Assert.That(player.Attributes[Stats.CurseBaseDmg], Is.EqualTo(baseCurse + 30f).Within(0.001f));
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp + 0.30f).Within(0.001f));
        Assert.That(player.Attributes[Stats.IsBrownPandaRingEquipped], Is.EqualTo(1f));
        var ringOnlyKillExp = await expCalc.CalculateAfterKillAsync(monster.Object).ConfigureAwait(false);
        Assert.That(ringOnlyKillExp, Is.EqualTo((int)(baseKillExp * 1.30)).Within(2));

        // Equipping Pet Panda (13/80): total EXP bonus in calculation becomes +65% (0.50 pet + 0.15 ring),
        // even though the ring itself has zero ItemOptions.
        var petPanda = CreateItem(config, 13, 80, FirstBagSlot);
        await player.Inventory.AddItemAsync(FirstBagSlot, petPanda).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, PetSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.IsPetPandaEquipped], Is.EqualTo(1f));
        var comboKillExp = await expCalc.CalculateAfterKillAsync(monster.Object).ConfigureAwait(false);
        Assert.That(comboKillExp, Is.EqualTo((int)(baseKillExp * 1.65)).Within(2));

        // Wearing a second transformation ring at the same time must be blocked.
        var secondRing = CreateItem(config, 13, 163, SecondBagSlot);
        await player.Inventory.AddItemAsync(SecondBagSlot, secondRing).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, SecondBagSlot, Storages.Inventory, RightRingSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.Null);
        Assert.That(player.Inventory.GetItem(SecondBagSlot), Is.SameAs(secondRing));
    }

    /// <summary>
    /// Verifies Robot Knight Ring (13/163): +30 dmg/curse, +10 defense, skin 625, no ring EXP bonus
    /// with or without a pet, and blocks a second transformation ring.
    /// </summary>
    [Test]
    public async Task RobotKnightRing_ValuesWithAndWithoutPet_AndBlocksSecondTransformationRingAsync()
    {
        var (player, config, context) = await CreateSeasonNinePlayerAsync().ConfigureAwait(false);
        using var _ = context;

        var baseExp = player.Attributes![Stats.BonusExperienceRate];
        var baseDmg = player.Attributes[Stats.BaseDamageBonus];
        var baseCurse = player.Attributes[Stats.CurseBaseDmg];
        var baseDef = player.Attributes[Stats.DefenseFinal];

        var ring = CreateItem(config, 13, 163, FirstBagSlot);
        await player.Inventory!.AddItemAsync(FirstBagSlot, ring).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, LeftRingSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.TransformationSkin], Is.EqualTo(625f));
        Assert.That(player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDmg + 30f).Within(0.001f));
        Assert.That(player.Attributes[Stats.CurseBaseDmg], Is.EqualTo(baseCurse + 30f).Within(0.001f));
        Assert.That(player.Attributes[Stats.DefenseFinal], Is.EqualTo(baseDef + 10f).Within(0.001f));
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp).Within(0.001f));

        // With Pet Skeleton (13/123, +30% EXP), the ring adds no extra EXP.
        var pet = CreateItem(config, 13, 123, FirstBagSlot);
        await player.Inventory.AddItemAsync(FirstBagSlot, pet).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, PetSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp + 0.30f).Within(0.001f));

        var secondRing = CreateItem(config, 13, 77, SecondBagSlot);
        await player.Inventory.AddItemAsync(SecondBagSlot, secondRing).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, SecondBagSlot, Storages.Inventory, RightRingSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.Null);
    }

    /// <summary>
    /// Verifies Mini Robot Ring (13/164): +30 dmg/curse, +7 attack speed, skin 626, no ring EXP bonus
    /// with or without a pet, and blocks a second transformation ring.
    /// </summary>
    [Test]
    public async Task MiniRobotRing_ValuesWithAndWithoutPet_AndBlocksSecondTransformationRingAsync()
    {
        var (player, config, context) = await CreateSeasonNinePlayerAsync().ConfigureAwait(false);
        using var _ = context;

        var baseExp = player.Attributes![Stats.BonusExperienceRate];
        var baseDmg = player.Attributes[Stats.BaseDamageBonus];
        var baseCurse = player.Attributes[Stats.CurseBaseDmg];
        var baseSpeed = player.Attributes[Stats.AttackSpeedAny];

        var ring = CreateItem(config, 13, 164, FirstBagSlot);
        await player.Inventory!.AddItemAsync(FirstBagSlot, ring).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, LeftRingSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.TransformationSkin], Is.EqualTo(626f));
        Assert.That(player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDmg + 30f).Within(0.001f));
        Assert.That(player.Attributes[Stats.CurseBaseDmg], Is.EqualTo(baseCurse + 30f).Within(0.001f));
        Assert.That(player.Attributes[Stats.AttackSpeedAny], Is.EqualTo(baseSpeed + 7f).Within(0.001f));
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp).Within(0.001f));

        var pet = CreateItem(config, 13, 80, FirstBagSlot);
        await player.Inventory.AddItemAsync(FirstBagSlot, pet).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, PetSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp + 0.50f).Within(0.001f));

        var secondRing = CreateItem(config, 13, 165, SecondBagSlot);
        await player.Inventory.AddItemAsync(SecondBagSlot, secondRing).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, SecondBagSlot, Storages.Inventory, RightRingSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.Null);
    }

    /// <summary>
    /// Verifies Great Heavenly Mage Ring (13/165): +40 dmg/curse, skin 642, no ring EXP bonus
    /// with or without a pet, and blocks a second transformation ring.
    /// </summary>
    [Test]
    public async Task GreatHeavenlyMageRing_ValuesWithAndWithoutPet_AndBlocksSecondTransformationRingAsync()
    {
        var (player, config, context) = await CreateSeasonNinePlayerAsync().ConfigureAwait(false);
        using var _ = context;

        var baseExp = player.Attributes![Stats.BonusExperienceRate];
        var baseDmg = player.Attributes[Stats.BaseDamageBonus];
        var baseCurse = player.Attributes[Stats.CurseBaseDmg];

        var ring = CreateItem(config, 13, 165, FirstBagSlot);
        await player.Inventory!.AddItemAsync(FirstBagSlot, ring).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, LeftRingSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.TransformationSkin], Is.EqualTo(642f));
        Assert.That(player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDmg + 40f).Within(0.001f));
        Assert.That(player.Attributes[Stats.CurseBaseDmg], Is.EqualTo(baseCurse + 40f).Within(0.001f));
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp).Within(0.001f));

        var pet = CreateItem(config, 13, 80, FirstBagSlot);
        await player.Inventory.AddItemAsync(FirstBagSlot, pet).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, PetSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp + 0.50f).Within(0.001f));

        var secondRing = CreateItem(config, 13, 163, SecondBagSlot);
        await player.Inventory.AddItemAsync(SecondBagSlot, secondRing).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, SecondBagSlot, Storages.Inventory, RightRingSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.Null);
    }

    /// <summary>
    /// Verifies Decoration Ring (13/169): +10% physical/wizardry damage, +10 attack speed, no curse,
    /// no transformation look, no ring EXP bonus with or without a pet, and can be worn with a transformation ring.
    /// </summary>
    [Test]
    public async Task DecorationRing_ValuesWithAndWithoutPet_AndCanBeWornWithTransformationRingAsync()
    {
        var (player, config, context) = await CreateSeasonNinePlayerAsync().ConfigureAwait(false);
        using var _ = context;

        var baseExp = player.Attributes![Stats.BonusExperienceRate];
        player.Attributes.GetComposableAttribute(Stats.MinimumPhysBaseDmg)!.AddElement(new SimpleElement(100f, AggregateType.AddRaw));
        player.Attributes.GetComposableAttribute(Stats.MaximumPhysBaseDmg)!.AddElement(new SimpleElement(100f, AggregateType.AddRaw));
        player.Attributes.GetComposableAttribute(Stats.MinimumWizBaseDmg)!.AddElement(new SimpleElement(100f, AggregateType.AddRaw));
        player.Attributes.GetComposableAttribute(Stats.MaximumWizBaseDmg)!.AddElement(new SimpleElement(100f, AggregateType.AddRaw));
        var baseMinPhys = player.Attributes[Stats.MinimumPhysBaseDmg];
        var baseMaxPhys = player.Attributes[Stats.MaximumPhysBaseDmg];
        var baseMinWiz = player.Attributes[Stats.MinimumWizBaseDmg];
        var baseMaxWiz = player.Attributes[Stats.MaximumWizBaseDmg];
        var baseMinCurse = player.Attributes[Stats.MinimumCurseBaseDmg];
        var baseMaxCurse = player.Attributes[Stats.MaximumCurseBaseDmg];
        var baseSpeed = player.Attributes[Stats.AttackSpeedAny];

        var decoration = CreateItem(config, 13, 169, FirstBagSlot);
        await player.Inventory!.AddItemAsync(FirstBagSlot, decoration).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, LeftRingSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(LeftRingSlot), Is.SameAs(decoration));
        Assert.That(player.Attributes[Stats.TransformationSkin], Is.Zero);
        Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(baseMinPhys * 1.1f).Within(0.01f));
        Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(baseMaxPhys * 1.1f).Within(0.01f));
        Assert.That(player.Attributes[Stats.MinimumWizBaseDmg], Is.EqualTo(baseMinWiz * 1.1f).Within(0.01f));
        Assert.That(player.Attributes[Stats.MaximumWizBaseDmg], Is.EqualTo(baseMaxWiz * 1.1f).Within(0.01f));
        Assert.That(player.Attributes[Stats.MinimumCurseBaseDmg], Is.EqualTo(baseMinCurse).Within(0.01f));
        Assert.That(player.Attributes[Stats.MaximumCurseBaseDmg], Is.EqualTo(baseMaxCurse).Within(0.01f));
        Assert.That(player.Attributes[Stats.AttackSpeedAny], Is.EqualTo(baseSpeed + 10f).Within(0.001f));
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp).Within(0.001f));

        var pet = CreateItem(config, 13, 80, FirstBagSlot);
        await player.Inventory.AddItemAsync(FirstBagSlot, pet).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, FirstBagSlot, Storages.Inventory, PetSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp + 0.50f).Within(0.001f));

        // Decoration Ring is not a transformation ring, so it can be worn together with Brown Panda Ring.
        var pandaRing = CreateItem(config, 13, 77, SecondBagSlot);
        await player.Inventory.AddItemAsync(SecondBagSlot, pandaRing).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, SecondBagSlot, Storages.Inventory, RightRingSlot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.SameAs(pandaRing));
        Assert.That(player.Attributes[Stats.TransformationSkin], Is.EqualTo(646f));
    }

    /// <summary>
    /// Verifies Pink Panda Ring (13/78) remains switched off.
    /// </summary>
    [Test]
    public async Task PinkPandaRing_RemainsInactiveAsync()
    {
        var (_, config, context) = await CreateSeasonNinePlayerAsync().ConfigureAwait(false);
        using var _ = context;

        var pinkPanda = config.Items.Single(i => i.Group == 13 && i.Number == 78);
        Assert.That(pinkPanda.IsActive, Is.False);
    }

    /// <summary>
    /// Verifies moving a transformation ring between the left and right ring slots succeeds,
    /// and a player who already wears two transformation rings loses nothing and can take one off.
    /// </summary>
    [Test]
    public async Task TransformationRing_MoveBetweenSlots_AndAlreadyWearingTwoRemovesOneAsync()
    {
        var (player, config, context) = await CreateSeasonNinePlayerAsync().ConfigureAwait(false);
        using var _ = context;
        var moveAction = new MoveItemAction();

        // Moving one transformation ring from left ring slot to right ring slot and back must work.
        var ring1 = CreateItem(config, 13, 77, FirstBagSlot);
        await player.Inventory!.AddItemAsync(FirstBagSlot, ring1).ConfigureAwait(false);
        await moveAction.MoveItemAsync(player, FirstBagSlot, Storages.Inventory, LeftRingSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(LeftRingSlot), Is.SameAs(ring1));

        await moveAction.MoveItemAsync(player, LeftRingSlot, Storages.Inventory, RightRingSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.SameAs(ring1));
        Assert.That(player.Inventory.GetItem(LeftRingSlot), Is.Null);

        await moveAction.MoveItemAsync(player, RightRingSlot, Storages.Inventory, FirstBagSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(FirstBagSlot), Is.SameAs(ring1));

        // Simulate an existing character logging in with two transformation rings already equipped.
        var legacyRingA = CreateItem(config, 13, 10, LeftRingSlot);
        var legacyRingB = CreateItem(config, 13, 163, RightRingSlot);
        await player.Inventory.AddItemAsync(LeftRingSlot, legacyRingA).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(RightRingSlot, legacyRingB).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(LeftRingSlot), Is.SameAs(legacyRingA));
        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.SameAs(legacyRingB));

        // Taking one off to the bag must succeed.
        await moveAction.MoveItemAsync(player, RightRingSlot, Storages.Inventory, SecondBagSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(LeftRingSlot), Is.SameAs(legacyRingA));
        Assert.That(player.Inventory.GetItem(RightRingSlot), Is.Null);
        Assert.That(player.Inventory.GetItem(SecondBagSlot), Is.SameAs(legacyRingB));
    }

    /// <summary>
    /// Verifies <see cref="SeasonNineRingsUpdatePlugIn"/> uses localized <see cref="PlugInResources"/>
    /// across all four supported languages and keeps any ring values already customized by a host.
    /// </summary>
    [Test]
    public async Task SeasonNineRingsUpdatePlugIn_UsesLocalizedResourcesAndKeepsHostValuesAsync()
    {
        var plugin = new SeasonNineRingsUpdatePlugIn(() => true);
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var cultureName in new[] { "en", "de", "vi", "zh-CN" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
                Assert.That(plugin.Name, Is.Not.Null.And.Not.Empty);
                Assert.That(plugin.Description, Is.Not.Null.And.Not.Empty);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }

        var provider = new InMemoryPersistenceContextProvider();
        var dataInit = new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await dataInit.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        // Host customized 13/77 with their own single attribute before the update runs.
        var brownPanda = config.Items.Single(i => i.Group == 13 && i.Number == 77);
        brownPanda.BasePowerUpAttributes.Clear();
        var hostPowerUp = context.CreateNew<ItemBasePowerUpDefinition>();
        hostPowerUp.TargetAttribute = Stats.DefenseFinal.GetPersistent(config);
        hostPowerUp.BaseValue = 99f;
        hostPowerUp.AggregateType = AggregateType.AddRaw;
        brownPanda.BasePowerUpAttributes.Add(hostPowerUp);

        await plugin.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(brownPanda.BasePowerUpAttributes, Has.Count.EqualTo(1));
        Assert.That(brownPanda.BasePowerUpAttributes.Single().TargetAttribute?.Id, Is.EqualTo(Stats.DefenseFinal.Id));
        Assert.That(brownPanda.BasePowerUpAttributes.Single().BaseValue, Is.EqualTo(99f));
    }

    /// <summary>
    /// A database of an earlier version doesn't have the two new stats. The updates have to add them; otherwise the server doesn't start.
    /// </summary>
    /// <param name="hasRings">Whether an earlier version already added the rings, without their stats.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UpdatesAddTheNewStatsToAnExistingDatabaseAsync(bool hasRings)
    {
        var provider = new InMemoryPersistenceContextProvider();
        var dataInit = new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await dataInit.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var petPanda = config.Items.Single(i => i.Group == 13 && i.Number == 80);
        if (hasRings)
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
            config.Items.Single(i => i.Group == 13 && i.Number == 77).BasePowerUpAttributes.Clear();
        }

        petPanda.BasePowerUpAttributes.Remove(petPanda.BasePowerUpAttributes.Single(a => a.TargetAttribute?.Id == Stats.IsPetPandaEquipped.Id));
        foreach (var stat in new[] { Stats.IsPetPandaEquipped, Stats.IsBrownPandaRingEquipped })
        {
            config.Attributes.Remove(stat.GetPersistent(config));
        }

        if (!hasRings)
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        }

        await new SeasonNineRingsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(config.Attributes.Count(a => a.Id == Stats.IsPetPandaEquipped.Id), Is.EqualTo(1));
            Assert.That(config.Attributes.Count(a => a.Id == Stats.IsBrownPandaRingEquipped.Id), Is.EqualTo(1));
            Assert.That(petPanda.BasePowerUpAttributes.Any(a => a.TargetAttribute?.Id == Stats.IsPetPandaEquipped.Id), Is.True);
            Assert.That(config.Items.Single(i => i.Group == 13 && i.Number == 77).BasePowerUpAttributes.Any(a => a.TargetAttribute?.Id == Stats.IsBrownPandaRingEquipped.Id), Is.True);
        });
    }

    private static Item CreateItem(GameConfiguration config, byte group, short number, byte itemSlot)
    {
        var def = config.Items.Single(i => i.Group == group && i.Number == number);
        var item = new HNMO.Persistence.BasicModel.Item
        {
            Id = Guid.NewGuid(),
            Definition = def,
            Durability = def.Durability,
            ItemSlot = itemSlot,
        };

        foreach (var optDef in def.PossibleItemOptions)
        {
            foreach (var opt in optDef.PossibleOptions)
            {
                item.ItemOptions.Add(new HNMO.Persistence.BasicModel.ItemOptionLink { ItemOption = opt });
            }
        }

        return item;
    }

    private static async Task<(Player Player, GameConfiguration Config, HNMO.Persistence.IContext Context)> CreateSeasonNinePlayerAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var dataInit = new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await dataInit.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        var persistenceContext = provider.CreateNewContext();
        var config = (await persistenceContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(persistenceContext, config).ConfigureAwait(false);
        await new SeasonNineRingsUpdatePlugIn(() => true).ApplyUpdateAsync(persistenceContext, config).ConfigureAwait(false);

        var plugInManager = new HNMO.PlugIns.PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var mapInitializer = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(config, provider, mapInitializer, NullLoggerFactory.Instance, plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterClass = config.CharacterClasses.First(c => c.Number == 16); // Dark Knight
        player.Attributes![Stats.Level] = 10f;
        return (player, config, persistenceContext);
    }
}
