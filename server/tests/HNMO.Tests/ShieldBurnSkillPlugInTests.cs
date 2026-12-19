// <copyright file="ShieldBurnSkillPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Pathfinding;
using HNMO.PlugIns;

/// <summary>
/// The Season 9 skill Shield-Burn (621) cast through its skill plug-in, by a character who has learned it: it burns a
/// part of the target's shield, never its health, and doesn't cast (nor spend anything) when the Season 9 skills are off,
/// outside a Season 9 realm, in a safe zone or at a monster.
/// </summary>
/// <remarks>
/// No learning source for 618-621 exists in HNMO's data yet (no skill item, master tree row or level reward), so the
/// test learns the skill the way every such source does: <see cref="ISkillList.AddLearnedSkillAsync"/>.
/// </remarks>
[TestFixture]
public class ShieldBurnSkillPlugInTests
{
    /// <summary>A cast burns 25 % of the target's shield; the health stays, the caster pays 30 mana.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABurnTakesShieldAndNeverHealthAsync()
    {
        var (caster, target) = await CreateAsync(skillsEnabled: true, seasonNine: true).ConfigureAwait(false);

        await new ShieldBurnSkillPlugIn().PerformSkillAsync(caster, target, 621).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(target.Attributes![Stats.CurrentShield], Is.EqualTo(750));
            Assert.That(target.Attributes[Stats.CurrentHealth], Is.EqualTo(500));
            Assert.That(caster.Attributes![Stats.CurrentMana], Is.EqualTo(70));
        });
    }

    /// <summary>With the Season 9 skills switched off it doesn't cast and spends nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SwitchedOffItDoesNotCastAsync()
    {
        var (caster, target) = await CreateAsync(skillsEnabled: false, seasonNine: true).ConfigureAwait(false);

        await new ShieldBurnSkillPlugIn().PerformSkillAsync(caster, target, 621).ConfigureAwait(false);

        AssertNothingHappened(caster, target);
    }

    /// <summary>Outside a Season 9 realm (Season 6.3, Arena) it doesn't cast.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OutsideASeasonNineRealmItDoesNotCastAsync()
    {
        var (caster, target) = await CreateAsync(skillsEnabled: true, seasonNine: false).ConfigureAwait(false);

        await new ShieldBurnSkillPlugIn().PerformSkillAsync(caster, target, 621).ConfigureAwait(false);

        AssertNothingHappened(caster, target);
    }

    /// <summary>A target in a safe zone can't be burned; nothing is spent.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ATargetInASafeZoneIsNotBurnedAsync()
    {
        var (caster, target) = await CreateAsync(skillsEnabled: true, seasonNine: true).ConfigureAwait(false);
        var terrain = target.CurrentMap!.Terrain;
        terrain.SafezoneMap[target.Position.X, target.Position.Y] = true;

        await new ShieldBurnSkillPlugIn().PerformSkillAsync(caster, target, 621).ConfigureAwait(false);

        AssertNothingHappened(caster, target);
    }

    /// <summary>The game's targeted skill handling finds this plug-in for 621 (and the default one for the other S9 skills).</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheSkillHandlingFindsThePlugInAsync()
    {
        var (caster, _) = await CreateAsync(skillsEnabled: true, seasonNine: true).ConfigureAwait(false);
        var plugInManager = caster.GameContext.PlugInManager;

        Assert.That(plugInManager.GetStrategy<short, ITargetedSkillPlugin>(621), Is.InstanceOf<ShieldBurnSkillPlugIn>());
        Assert.That(plugInManager.GetStrategy<short, ITargetedSkillPlugin>(618), Is.InstanceOf<SpellOfProtectionSkillPlugIn>());
        Assert.That(plugInManager.GetStrategy<short, ITargetedSkillPlugin>(619), Is.InstanceOf<SpellOfRestrictionSkillPlugIn>());
        Assert.That(plugInManager.GetStrategy<short, ITargetedSkillPlugin>(620), Is.InstanceOf<SpellOfPursuitSkillPlugIn>());
    }

    /// <summary>Skills 618-620 apply protection, restriction and pursuit when enabled and spend 30 mana.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ProtectionRestrictionAndPursuitWorkAsync()
    {
        var (caster, target) = await CreateAsync(skillsEnabled: true, seasonNine: true).ConfigureAwait(false);
        target.Position = new Point(12, 10);
        foreach (short num in new short[] { 618, 619, 620 })
        {
            var sk = new HNMO.Persistence.BasicModel.Skill { Number = num, Name = $"Skill {num}", Range = 3, SkillType = num == 619 ? SkillType.Other : SkillType.Buff, Target = SkillTarget.Explicit };
            sk.ConsumeRequirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 30 });
            caster.GameContext.Configuration.Skills.Add(sk);
            await caster.SkillList!.AddLearnedSkillAsync(sk).ConfigureAwait(false);
        }

        await new SpellOfProtectionSkillPlugIn().PerformSkillAsync(caster, target, 618).ConfigureAwait(false);
        Assert.That(caster.Attributes![Stats.DamageReceiveDecrement], Is.EqualTo(0.85f).Within(0.01f));
        Assert.That(caster.Attributes[Stats.CurrentMana], Is.EqualTo(70));

        await new SpellOfRestrictionSkillPlugIn().PerformSkillAsync(caster, target, 619).ConfigureAwait(false);
        Assert.That(target.Attributes![Stats.IsFrozen], Is.EqualTo(1));
        Assert.That(caster.Attributes[Stats.CurrentMana], Is.EqualTo(40));

        await new SpellOfPursuitSkillPlugIn().PerformSkillAsync(caster, target, 620).ConfigureAwait(false);
        Assert.That(caster.Position, Is.EqualTo(target.Position));
        Assert.That(caster.Attributes[Stats.CurrentMana], Is.EqualTo(10));
    }

    /// <summary>
    /// Verifies Season 9 skills 618-621 receive Group 15 monster-drop scrolls (37-40) via
    /// <see cref="HNMO.Persistence.Initialization.Updates.SeasonNine.SeasonNineSystemsUpdatePlugIn"/>,
    /// so a normal qualified player can consume them via <see cref="HNMO.GameLogic.PlayerActions.ItemConsumeActions.LearnablesConsumeHandlerPlugIn"/> and learn each skill.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NormalPlayerCanObtainAndLearnSeasonNineSkillsViaScrollConsumeAsync()
    {
        var pluginConfig = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true, SeasonNineSkillsEnabled = true }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([pluginConfig]);
        SeasonNineSystemsPlugIn.Get(gameContext)!.IsSeasonNineRealm = () => true;

        var persistence = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using var ctx = persistence.CreateNewContext();
        var gameConfig = (GameConfiguration)gameContext.Configuration;
        var wizardClass = new HNMO.Persistence.BasicModel.CharacterClass { Id = Guid.NewGuid(), Number = 0, Name = "Dark Wizard", CanGetCreated = true };
        var rfClass = new HNMO.Persistence.BasicModel.CharacterClass { Id = Guid.NewGuid(), Number = 24, Name = "Rage Fighter", CanGetCreated = true };
        gameConfig.CharacterClasses.Add(wizardClass);
        gameConfig.CharacterClasses.Add(rfClass);
        var manaAttr = new HNMO.Persistence.BasicModel.AttributeDefinition(Stats.CurrentMana.Id, "CurrentMana", "");
        gameConfig.Attributes.Add(manaAttr);

        var update = new HNMO.Persistence.Initialization.Updates.SeasonNine.SeasonNineSystemsUpdatePlugIn(() => true);
        await update.ApplyUpdateAsync(ctx, gameConfig).ConfigureAwait(false);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterClass = wizardClass;

        var consumeAction = new HNMO.GameLogic.PlayerActions.ItemConsumeActions.ItemConsumeAction();
        foreach (var (scrollNumber, skillNumber) in new (byte Scroll, short Skill)[] { (37, 618), (38, 619), (39, 620), (40, 621) })
        {
            var scrollDef = gameConfig.Items.FirstOrDefault(i => i.Group == 15 && i.Number == scrollNumber);
            Assert.That(scrollDef, Is.Not.Null, $"Scroll 15:{scrollNumber} must exist");
            Assert.That(scrollDef!.DropsFromMonsters, Is.True, $"Scroll 15:{scrollNumber} must drop from monsters");
            Assert.That(scrollDef.Skill?.Number, Is.EqualTo(skillNumber));
            Assert.That(scrollDef.QualifiedCharacters.Contains(wizardClass), Is.True);
            Assert.That(scrollDef.QualifiedCharacters.Contains(rfClass), Is.False);

            var scrollItem = ctx.CreateNew<HNMO.Persistence.BasicModel.Item>();
            scrollItem.Definition = scrollDef;
            scrollItem.Durability = 1;
            Assert.That(await player.Inventory!.AddItemAsync(scrollItem).ConfigureAwait(false), Is.True);

            await consumeAction.HandleConsumeRequestAsync(player, scrollItem.ItemSlot, 0, HNMO.GameLogic.PlayerActions.ItemConsumeActions.FruitUsage.Undefined).ConfigureAwait(false);
            Assert.That(player.SkillList!.ContainsSkill((ushort)skillNumber), Is.True, $"Player must learn S9 skill {skillNumber} on scroll consume");
        }
    }

    private static void AssertNothingHappened(Player caster, Player target)
    {
        Assert.Multiple(() =>
        {
            Assert.That(target.Attributes![Stats.CurrentShield], Is.EqualTo(1000));
            Assert.That(target.Attributes[Stats.CurrentHealth], Is.EqualTo(500));
            Assert.That(caster.Attributes![Stats.CurrentMana], Is.EqualTo(100));
        });
    }

    private static async Task<(Player Caster, Player Target)> CreateAsync(bool skillsEnabled, bool seasonNine)
    {
        var configuration = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true, SeasonNineSkillsEnabled = skillsEnabled, ShieldBurnSdPercent = 25 }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([configuration]);
        SeasonNineSystemsPlugIn.Get(gameContext)!.IsSeasonNineRealm = () => seasonNine;

        var shieldBurn = new HNMO.Persistence.BasicModel.Skill
        {
            Number = ShieldBurnSkillPlugIn.ShieldBurnSkillNumber,
            Name = "Shield-Burn",
            Range = 3,
            SkillType = SkillType.Other,
            Target = SkillTarget.Explicit,
        };
        shieldBurn.ConsumeRequirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 30 });
        gameContext.Configuration.Skills.Add(shieldBurn);

        var caster = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        caster.CurrentMap!.Definition.TerrainData ??= new byte[ushort.MaxValue + 3];
        caster.Position = new Point(10, 10);
        target.Position = new Point(11, 10);
        await caster.SkillList!.AddLearnedSkillAsync(shieldBurn).ConfigureAwait(false);
        caster.Attributes![Stats.CurrentMana] = 100;
        target.Attributes![Stats.CurrentShield] = 1000;
        target.Attributes[Stats.CurrentHealth] = 500;
        return (caster, target);
    }
}
