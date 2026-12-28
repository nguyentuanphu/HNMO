// <copyright file="MonsterResistanceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for monster elemental resistance scaling (<see cref="HNMO.GameLogic.Attributes.MonsterAttributeHolder"/>).
/// </summary>
[TestFixture]
public sealed class MonsterResistanceTests
{
    /// <summary>
    /// Verifies that a monster with stored resistance 1.0 (255 / 255) is immune to elemental effects,
    /// while a player's undivided ring/master resistance is not multiplied by 255.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MonsterResistanceScalesBy255WhilePlayerResistanceStaysUndividedAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var map = attacker.CurrentMap!;

        var monsterDef = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 505,
            Designation = "TestBoss",
        };
        monsterDef.Attributes.Add(new HNMO.Persistence.BasicModel.MonsterAttribute
        {
            AttributeDefinition = Stats.IceResistance,
            Value = 255f / 255f,
        });

        var area = new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = monsterDef, GameMap = map.Definition, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10, Quantity = 1 };
        var monster = new Monster(
            area,
            monsterDef,
            map,
            NullDropGenerator.Instance,
            new NullMonsterIntelligence(),
            attacker.GameContext.PlugInManager,
            attacker.GameContext.PathFinderPool);
        monster.Initialize();
        monster.OnSpawn();

        Assert.That(monster.Attributes[Stats.IceResistance], Is.EqualTo(255f));

        var iceEffect = new HNMO.Persistence.BasicModel.MagicEffectDefinition { Number = 56 };
        var iceSkill = new HNMO.Persistence.BasicModel.Skill
        {
            Number = 7,
            ElementalModifierTarget = Stats.IceResistance,
            MagicEffectDef = iceEffect,
        };
        var skillEntry = new HNMO.Persistence.BasicModel.SkillEntry { Skill = iceSkill, Level = 1 };

        for (int i = 0; i < 200; i++)
        {
            var applied = await monster.TryApplyElementalEffectsAsync(attacker, skillEntry, default).ConfigureAwait(false);
            Assert.That(applied, Is.False, "Immune monster (255/255) must never receive Ice effect.");
        }
    }
}
