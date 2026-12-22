// <copyright file="ClassicWebsiteGuideTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;

/// <summary>Tests that the public guide of a Classic world doesn't promise skills and quests which players can't use there.</summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicWebsiteGuideTests
{
    /// <summary>Resets the realm override.</summary>
    [TearDown]
    public void TearDown() => ClassicRules.ActiveOverride = null;

    /// <summary>The guide lists later skills and quests only outside of Classic.</summary>
    /// <param name="classic">If set to <c>true</c>, the world is Classic.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void GuideHidesLaterSkillsAndQuestsOnlyOnClassic(bool classic)
    {
        ClassicRules.ActiveOverride = classic;
        using var persistence = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = persistence.CreateNew<GameConfiguration>();
        var characterClass = persistence.CreateNew<CharacterClass>();
        foreach (var number in new short[] { 41, 700 })
        {
            var skill = persistence.CreateNew<Skill>();
            skill.Number = number;
            skill.QualifiedCharacters.Add(characterClass);
            configuration.Skills.Add(skill);
        }

        var npc = persistence.CreateNew<MonsterDefinition>();
        foreach (var (group, number) in new (short, short)[] { (0, 1), (18, 1) })
        {
            var quest = persistence.CreateNew<QuestDefinition>();
            ((IIdentifiable)quest).Id = new Guid(0x700, group, number, new byte[8]); // as it is shipped
            quest.Group = group;
            quest.Number = number;
            npc.Quests.Add(quest);
        }

        var skills = JsonSerializer.SerializeToNode(WebsiteClassGuideProjection.Build(configuration, characterClass))!["skills"]!.AsArray();
        var quests = JsonSerializer.SerializeToNode(WebsiteServerGuideExtrasProjection.Build([npc], false, false, false))!["quests"]!.AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(skills, Has.Count.EqualTo(classic ? 1 : 2));
            Assert.That(quests, Has.Count.EqualTo(classic ? 1 : 2));
        });
    }
}
