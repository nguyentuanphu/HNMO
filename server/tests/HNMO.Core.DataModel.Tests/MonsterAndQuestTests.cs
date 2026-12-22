// <copyright file="MonsterAndQuestTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Properties;

/// <summary>
/// Tests monsters, their quests and the limits of quests.
/// </summary>
[TestFixture]
internal class MonsterAndQuestTests
{
    private static readonly QuestRewardType[] WireTypes = [QuestRewardType.Experience, QuestRewardType.Money, QuestRewardType.Item, QuestRewardType.GensAttribution];

    /// <summary>DM-042. Definitions are compared by their id, and the first one counts.</summary>
    [Test]
    public void MonsterFindsItsAttributes()
    {
        var level = new AttributeDefinition(Guid.NewGuid(), "Level", null);
        var defense = new AttributeDefinition(Guid.NewGuid(), "Defense", null);
        var monster = new TestMonster(new(), new() { AttributeDefinition = level, Value = 80 }, new() { AttributeDefinition = level, Value = 90 });

        Assert.That(monster[level], Is.EqualTo(80f));
        Assert.That(monster[new(level.Id, "Other label", null)], Is.EqualTo(80f));
        Assert.That(() => monster[defense], Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    [SetCulture("vi-VN")]
    public void MonstersAndQuestsShowTheirNames()
    {
        var monster = new MonsterDefinition { Designation = "Monster A||vi=Quái A", Number = 2345 };
        var quest = new QuestDefinition { Name = "Quest A||vi=Nhiệm vụ A", Number = 1 };
        var kills = new QuestMonsterKillRequirement { Monster = monster, MinimumNumber = 20 };

        Assert.That(monster.ToString(), Is.EqualTo("Quái A (2345)"));
        Assert.That(new MonsterDefinition().ToString(), Is.EqualTo(" (0)"));
        Assert.That(quest.ToString(), Is.EqualTo("Nhiệm vụ A"));
        Assert.That(new QuestDefinition().ToString(), Is.Null);
        Assert.That(kills.ToString(), Is.EqualTo("20x Quái A (2345)"));
        Assert.That(new QuestMonsterKillRequirement().ToString(), Is.EqualTo("0x "));
        Assert.That(new QuestItemRequirement { Item = new() { Name = "Item A||vi=Vật phẩm A", Number = 1 }, MinimumNumber = 2 }.ToString(), Is.EqualTo("2 x Vật phẩm A"));
        Assert.That(new QuestItemRequirement().ToString(), Is.EqualTo("0 x "));
        Assert.That(new QuestMonsterKillRequirementState { Requirement = kills, KillCount = 7 }.ToString(), Is.EqualTo("7/20 Quái A (2345)"));
        Assert.That(new QuestMonsterKillRequirementState().ToString(), Is.EqualTo("0/ "));
        Assert.That(new CharacterQuestState { Group = 4, LastFinishedQuest = quest }.ToString(), Is.EqualTo("#4, Last finished: 'Nhiệm vụ A', Active: ''"));
        Assert.That(new CharacterQuestState { ActiveQuest = quest }.ToString(), Is.EqualTo("#0, Last finished: '', Active: 'Nhiệm vụ A'"));
    }

    /// <summary>The ranges do not depend on each other, whichever is set first.</summary>
    [Test]
    public void ViewRangeCanBeLowerThanAttackRange()
    {
        var attackFirst = new MonsterDefinition { AttackRange = 8, ViewRange = 3 };
        var viewFirst = new MonsterDefinition { ViewRange = 3, AttackRange = 8 };
        Assert.That((attackFirst.AttackRange, attackFirst.ViewRange), Is.EqualTo(((byte)8, (short)3)));
        Assert.That((viewFirst.AttackRange, viewFirst.ViewRange), Is.EqualTo(((byte)8, (short)3)));
    }

    /// <summary>The text does not say which culture the value follows, so the test only has a whole number. The culture is unconfirmed.</summary>
    [Test]
    public void MonsterAttributeShowsBoth()
    {
        var level = new AttributeDefinition(Guid.NewGuid(), "Level", null);
        Assert.That(new MonsterAttribute { AttributeDefinition = level, Value = 80 }.ToString(), Is.EqualTo($"{level}: 80"));
        Assert.That(new MonsterAttribute().ToString(), Is.EqualTo(": 0"));
    }

    /// <summary>DM-047.</summary>
    [Test]
    public void FourRewardsAreSent()
    {
        Assert.That(Enum.GetValues<QuestRewardType>().Where(x => x.IsWireReward()), Is.EquivalentTo(WireTypes));
        Assert.That(((QuestRewardType)99).IsWireReward(), Is.False);
    }

    /// <summary>DM-048.</summary>
    [Test]
    public void FiveOfEachAreAllowed()
    {
        QuestRewardType[] rewards = [.. WireTypes, QuestRewardType.Item, QuestRewardType.Skill, QuestRewardType.Attribute, QuestRewardType.LevelUpPoints];
        var quest = new TestQuest(3, 2, rewards);

        Assert.That(QuestDefinitionValidation.GetConditionCount(quest), Is.EqualTo(5));
        Assert.That(QuestDefinitionValidation.GetWireRewardCount(quest), Is.EqualTo(5));
        Assert.That(QuestDefinitionValidation.GetLimitViolations(Configure([quest])), Is.Empty);
    }

    /// <summary>DM-049 for labels and counts.</summary>
    [Test]
    [SetCulture("vi-VN")]
    [SetUICulture("vi-VN")]
    public void SixOfEachAreTooMany()
    {
        var rewards = Enumerable.Repeat(QuestRewardType.Item, 6).ToArray();
        var named = new TestQuest(3, 3, rewards) { Name = "Marlon||vi=Khác", Group = 1, Number = 2 };
        var blank = new TestQuest(6, 0, rewards) { Name = " ||vi=Khác", Group = 3, Number = 4 };
        var unnamed = new TestQuest(0, 6, rewards) { Group = 5, Number = 6 };

        Assert.That(QuestDefinitionValidation.GetLimitViolations(Configure([named, blank], [unnamed])), Is.EqualTo(new QuestDefinitionValidation.QuestLimitViolation[]
        {
            new(named, "'Marlon' (1, 2)", 6, 6), new(blank, "(3, 4)", 6, 6), new(unnamed, "(5, 6)", 6, 6),
        }));
    }

    /// <summary>DM-049. The errors follow the culture of the user interface.</summary>
    [Test]
    [SetCulture("en-US")]
    [SetUICulture("en-US")]
    public void ErrorsAreShownInBothLanguages()
    {
        var quest = new TestQuest(2, 4, Enumerable.Repeat(QuestRewardType.Item, 7).ToArray()) { Name = "Marlon||vi=Khác", Group = 1, Number = 2 };

        string[] english = ["Quest 'Marlon' (1, 2) defines 6 conditions (maximum is 5).", "Quest 'Marlon' (1, 2) defines 7 wire rewards (maximum is 5)."];
        Assert.That(QuestDefinitionValidation.GetLimitErrors(quest), Is.EqualTo(english));
        Assert.That(() => QuestDefinitionValidation.Validate(quest), Throws.TypeOf<InvalidOperationException>().With.Message.EqualTo(string.Join(" ", english)));

        CultureInfo.CurrentUICulture = new("vi-VN");
        string[] vietnamese = ["Nhiệm vụ 'Marlon' (1, 2) khai báo 6 điều kiện (tối đa là 5).", "Nhiệm vụ 'Marlon' (1, 2) khai báo 7 phần thưởng hiển thị (tối đa là 5)."];
        Assert.That(QuestDefinitionValidation.GetLimitErrors(quest), Is.EqualTo(vietnamese));
        Assert.That(() => QuestDefinitionValidation.Validate(quest), Throws.TypeOf<InvalidOperationException>().With.Message.EqualTo(string.Join(" ", vietnamese)));
    }

    /// <summary>The culture of the class of the texts comes before that of the user interface.</summary>
    [Test]
    [SetUICulture("en-US")]
    public void ErrorsFollowTheCultureOfTheTexts()
    {
        Resources.Culture = new("vi");
        try
        {
            Assert.That(QuestDefinitionValidation.GetLimitErrors(new TestQuest(6) { Name = " ", Group = 3, Number = 4 }), Is.EqualTo(new[] { "Nhiệm vụ (3, 4) khai báo 6 điều kiện (tối đa là 5)." }));
        }
        finally
        {
            Resources.Culture = null;
        }
    }

    [Test]
    [SetUICulture("en-US")]
    public void OnlyExceededLimitsAreErrors()
    {
        var wire = Enumerable.Repeat(QuestRewardType.Money, 6).ToArray();
        Assert.That(QuestDefinitionValidation.GetLimitErrors(new TestQuest(5, 1)), Is.EqualTo(new[] { "Quest (0, 0) defines 6 conditions (maximum is 5)." }));
        Assert.That(QuestDefinitionValidation.GetLimitErrors(new TestQuest(5, 0, wire)), Is.EqualTo(new[] { "Quest (0, 0) defines 6 wire rewards (maximum is 5)." }));

        var allowed = new TestQuest(5, 0, wire[1..]);
        Assert.That(QuestDefinitionValidation.GetLimitErrors(allowed), Is.Empty);
        Assert.That(() => QuestDefinitionValidation.Validate(allowed), Throws.Nothing);
        Assert.That(() => QuestDefinitionValidation.Validate(new QuestDefinition()), Throws.Nothing);
        Assert.That(() => QuestDefinitionValidation.Validate((QuestDefinition)null!), Throws.ArgumentNullException);
    }

    /// <summary>DM-049 for the names of the members. Each error is one result with all of them.</summary>
    [Test]
    [SetUICulture("en-US")]
    public void QuestValidatesItself()
    {
        IValidatableObject quest = new TestQuest(6, 0, Enumerable.Repeat(QuestRewardType.Experience, 6).ToArray()) { Group = 3, Number = 4 };
        var results = quest.Validate(new(quest)).ToList();

        Assert.That(results.Select(x => x.ErrorMessage), Is.EqualTo(new[] { "Quest (3, 4) defines 6 conditions (maximum is 5).", "Quest (3, 4) defines 6 wire rewards (maximum is 5)." }));
        Assert.That(results.Select(x => x.MemberNames), Is.All.EqualTo(new[] { "RequiredItems", "RequiredMonsterKills", "Rewards" }));
        Assert.That(((IValidatableObject)new TestQuest(5)).Validate(new(quest)), Is.Empty);
    }

    /// <summary>DM-050. All errors of all quests are joined, and a shared quest counts once.</summary>
    [Test]
    [SetUICulture("en-US")]
    public void ConfigurationIsValidatedAsAWhole()
    {
        var first = new TestQuest(6, 0, Enumerable.Repeat(QuestRewardType.Item, 6).ToArray()) { Number = 1 };
        var (allowed, second) = (new TestQuest(5) { Number = 2 }, new TestQuest(0, 7) { Number = 3 });
        const string message = "Quest (0, 1) defines 6 conditions (maximum is 5). Quest (0, 1) defines 6 wire rewards (maximum is 5). Quest (0, 3) defines 7 conditions (maximum is 5).";

        Assert.That(() => QuestDefinitionValidation.Validate(Configure([first, allowed], [first, second])), Throws.TypeOf<InvalidOperationException>().With.Message.EqualTo(message));
        Assert.That(() => QuestDefinitionValidation.Validate(Configure([allowed])), Throws.Nothing);
        Assert.That(() => QuestDefinitionValidation.Validate(new GameConfiguration()), Throws.Nothing);
        Assert.That(() => QuestDefinitionValidation.Validate((GameConfiguration)null!), Throws.ArgumentNullException);
    }

    /// <summary>The numbers in a label do not follow the culture.</summary>
    [Test]
    public void LabelIsInvariant()
    {
        var before = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "~";
        try
        {
            CultureInfo.CurrentCulture = culture;
            var labels = QuestDefinitionValidation.GetLimitViolations(Configure([new TestQuest(6) { Group = -1, Number = -2 }, new TestQuest(6) { Name = "A", Group = -3 }])).Select(x => x.QuestLabel);
            Assert.That(labels, Is.EqualTo(new[] { "(-1, -2)", "'A' (-3, 0)" }));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    /// <summary>DM-050.</summary>
    [Test]
    public void SharedQuestIsReportedOnce()
    {
        var quest = new TestQuest(6);
        Assert.That(QuestDefinitionValidation.GetLimitViolations(Configure([quest], [quest])), Has.Count.EqualTo(1));
        Assert.That(QuestDefinitionValidation.GetLimitViolations(new()), Is.Empty);
        Assert.That(() => QuestDefinitionValidation.GetLimitViolations(null!), Throws.ArgumentNullException);
    }

    /// <summary>Quests are told apart as objects, not by their names, numbers or counts.</summary>
    [Test]
    public void EqualQuestsAreReportedOneByOne()
    {
        var (first, second) = (new TestQuest(6) { Name = "Quest A", Group = 7, Number = 8 }, new TestQuest(6) { Name = "Quest A", Group = 7, Number = 8 });
        var violations = QuestDefinitionValidation.GetLimitViolations(Configure([first, second], [first]));
        Assert.That(violations, Has.Count.EqualTo(2));
        Assert.That(violations.Select(x => x.Quest), Is.EqualTo(new[] { first, second }).Using<QuestDefinition>(ReferenceEquals));
    }

    /// <summary>The rule names all monsters, without a condition.</summary>
    [Test]
    public void QuestsOfInactiveMonstersCount()
    {
        var quest = new TestQuest(6);
        var configuration = Configure([quest]);
        configuration.Monsters.Single().IsActive = false;
        Assert.That(QuestDefinitionValidation.GetLimitViolations(configuration).Select(x => x.Quest), Is.EqualTo(new[] { quest }));
    }

    [Test]
    public void MissingPartsCountAsNone()
    {
        Assert.That(QuestDefinitionValidation.GetConditionCount(new()), Is.Zero);
        Assert.That(QuestDefinitionValidation.GetWireRewardCount(new()), Is.Zero);
    }

    /// <summary>One limit is enough for a violation. The counts are compared with those which were put in.</summary>
    [Test]
    public void EitherLimitCounts()
    {
        var input = new Random(50);
        var types = Enum.GetValues<QuestRewardType>();
        for (var i = 0; i < 1000; i++)
        {
            var rewards = Enumerable.Range(0, input.Next(14)).Select(_ => types[input.Next(types.Length)]).ToArray();
            var (items, kills, wire) = (input.Next(5), input.Next(5), rewards.Count(WireTypes.Contains));
            var quest = new TestQuest(items, kills, rewards) { Name = "Quest" };

            var violations = QuestDefinitionValidation.GetLimitViolations(Configure([quest]));

            Assert.That(violations.Select(x => (x.Quest, x.ConditionCount, x.WireRewardCount)), Is.EqualTo(items + kills > 5 || wire > 5 ? new[] { (quest, items + kills, wire) } : []));
        }
    }

    /// <summary>Creates a configuration with one monster for each list of quests.</summary>
    private static TestConfiguration Configure(params QuestDefinition[][] questsOfMonsters)
    {
        var configuration = new TestConfiguration();
        foreach (var quests in questsOfMonsters)
        {
            var monster = new TestMonster();
            Array.ForEach(quests, monster.Quests.Add);
            configuration.Monsters.Add(monster);
        }

        return configuration;
    }
}
