// <copyright file="ArenaTemplateDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>The Arena's default characters with the real game data: a new character of every class can wear its gear and knows its skills.</summary>
[TestFixture]
public class ArenaTemplateDataTest
{
    /// <summary>Every template item exists, belongs to the first class of its family and its requirements are met; the class has skills.</summary>
    [Test]
    public async Task EveryFirstClassWearsItsGearAndKnowsItsSkillsAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var provider = new InMemoryPersistenceContextProvider();
        var initializer = new MapInitializer(configuration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var game = new GameContext(configuration, provider, initializer, NullLoggerFactory.Instance, new PlugInManager(null, NullLoggerFactory.Instance, null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        initializer.PlugInManager = game.PlugInManager;
        initializer.PathFinderPool = game.PathFinderPool;
        ArenaRules.ActiveForTests.Value = true;
        var plugIn = new ArenaPlugIn();

        var unmet = new List<string>();
        foreach (var template in ArenaConfiguration.DefaultTemplates())
        {
            var characterClass = configuration.CharacterClasses.Single(c => c.Number == template.ClassFamily * 4);
            var character = context.CreateNew<Character>();
            character.Name = "Fighter";
            character.CharacterClass = characterClass;
            character.Inventory = context.CreateNew<ItemStorage>();
            character.State = HeroState.PlayerKiller2ndStage;
            character.PlayerKillCount = 5;
            foreach (var stat in characterClass.StatAttributes)
            {
                character.Attributes.Add(context.CreateNew<StatAttribute>(stat.Attribute!, stat.BaseValue));
            }

            var player = new TestPlayer(game);
            await plugIn.ApplyTemplateAsync(player, character).ConfigureAwait(false);

            float ValueOf(AttributeDefinition attribute) =>
                character.Attributes.First(a => a.Definition == (BotProgression.TotalToBaseStat(attribute) ?? attribute)).Value;

            var worn = character.Inventory.Items.Where(i => i.ItemSlot < 12).ToList();
            Assert.That(worn, Has.Count.EqualTo(template.Items.Count), $"{template.Name}: every item exists");
            foreach (var item in worn)
            {
                var name = $"{template.Name}: {item.Definition!.Name} ({item.Definition.Group}/{item.Definition.Number})";
                Assert.That(item.Definition.QualifiedCharacters, Does.Contain(characterClass), $"{name} fits the first class");
                Assert.That(item.Definition.ItemSlot?.ItemSlots, Does.Contain((int)item.ItemSlot), $"{name} fits the slot");
                foreach (var (attribute, value) in item.GetRequirements(configuration))
                {
                    if (ValueOf(attribute) < value)
                    {
                        unmet.Add($"{name} needs {value} {attribute.Designation}, not {ValueOf(attribute)}");
                    }
                }
            }

            var skills = character.LearnedSkills.Select(s => s.Skill!).ToList();
            TestContext.Out.WriteLine($"{template.Name}: {string.Join(", ", skills.Select(s => s.Name))}");
            Assert.That(skills, Is.Not.Empty, $"{template.Name} knows skills");
            Assert.That(skills, Is.Unique, template.Name);
            Assert.That(skills.All(s => s.QualifiedCharacters.Contains(characterClass)), Is.True, template.Name);
            Assert.That(skills.Select(s => s.Number), Does.Not.Contain((short)63), "nobody summons the party into a battle");
            Assert.That((character.State, character.PlayerKillCount), Is.EqualTo((HeroState.Normal, 0)), "old murderers begin anew");

            // The template is applied on every entry.
            await plugIn.ApplyTemplateAsync(player, character).ConfigureAwait(false);
            Assert.That(character.LearnedSkills, Has.Count.EqualTo(skills.Count), $"{template.Name} learns every skill once");
        }

        Assert.That(string.Join("\n", unmet), Is.Empty);
    }

    private sealed class TestPlayer(IGameContext gameContext) : Player(gameContext);
}
