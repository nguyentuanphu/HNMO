// <copyright file="QuestRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.Limits;

/// <summary>Tests who can select and start a quest, and which letters exist.</summary>
[TestFixture]
internal class QuestRuleTests
{
    private static readonly QuestRequest Allowed = new()
    {
        Exists = true,
        Level = 150,
        MinimumLevel = 150,
        MaximumLevel = 150,
        Money = 700,
        RequiredMoney = 700,
    };

    [Test]
    public void EverythingFits()
    {
        Assert.That(Allowed.CheckSelection(), Is.EqualTo(QuestRequestResult.Allowed));
        Assert.That(Allowed.CheckStart(), Is.EqualTo(QuestRequestResult.Allowed));
        Assert.That((Allowed with { IsFinished = true, IsRepeatable = true }).CheckStart(), Is.EqualTo(QuestRequestResult.Allowed));
        Assert.That((Allowed with { IsFinished = true, IsRepeatable = true }).CheckSelection(), Is.EqualTo(QuestRequestResult.Allowed));
    }

    /// <summary>When a quest is selected, an active quest of the group counts before the level. The money doesn't matter yet.</summary>
    [Test]
    public void Selection()
    {
        Assert.That((Allowed with { Exists = false, HasActiveQuestInGroup = true }).CheckSelection(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { HasActiveQuestInGroup = true, Level = 149, IsFinished = true }).CheckSelection(), Is.EqualTo(QuestRequestResult.ShowActiveQuest));
        Assert.That((Allowed with { IsFinished = true }).CheckSelection(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { Level = 149 }).CheckSelection(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { Level = 151 }).CheckSelection(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { Money = 0 }).CheckSelection(), Is.EqualTo(QuestRequestResult.Allowed));
    }

    /// <summary>When a quest is started, the level counts before an active quest of the group, and the money comes last.</summary>
    [Test]
    public void Start()
    {
        Assert.That((Allowed with { Exists = false, HasActiveQuestInGroup = true }).CheckStart(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { HasActiveQuestInGroup = true, Level = 149 }).CheckStart(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { HasActiveQuestInGroup = true, Level = 151 }).CheckStart(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { HasActiveQuestInGroup = true, IsFinished = true, Money = 0 }).CheckStart(), Is.EqualTo(QuestRequestResult.ShowActiveQuest));
        Assert.That((Allowed with { IsFinished = true, Money = 0 }).CheckStart(), Is.EqualTo(QuestRequestResult.Refused));
        Assert.That((Allowed with { Money = 699 }).CheckStart(), Is.EqualTo(QuestRequestResult.NotEnoughMoney));
    }

    /// <summary>A highest level of 0 means no upper level cap.</summary>
    [Test]
    public void TheHighestLevelAlwaysCounts()
    {
        var quest = Allowed with { MinimumLevel = 0, MaximumLevel = 0 };
        Assert.That(quest.CheckSelection(), Is.EqualTo(QuestRequestResult.Allowed));
        Assert.That(quest.CheckStart(), Is.EqualTo(QuestRequestResult.Allowed));
    }

    /// <summary>Requests for letters which don't exist are ignored (MESSENGER-BOUNDS-001).</summary>
    /// <param name="count">The number of letters.</param>
    /// <param name="index">The requested index.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(0, 0, false)]
    [TestCase(1, 0, true)]
    [TestCase(2, 2, false)]
    [TestCase(2, 1, true)]
    [TestCase(2, -1, false)]
    public void Letters(int count, int index, bool expected) => Assert.That(LetterLimits.Exists(count, index), Is.EqualTo(expected));
}
