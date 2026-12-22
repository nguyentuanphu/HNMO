// <copyright file="ComboStateMachineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the recognition of combos.
/// </summary>
[TestFixture]
internal class ComboStateMachineTests
{
    /// <summary>GL-COMBAT-032.</summary>
    [Test]
    public void DifferentSkillsInOrderAreACombo()
    {
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);

        Assert.That(combo.RegisterSkill(19, 1), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Skill1Used));
        clock.Advance(800);
        Assert.That(combo.RegisterSkill(41, 2), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Skill2Used));
        clock.Advance(1500);
        Assert.That(combo.RegisterSkill(42, 2), Is.True);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Initial));
    }

    [TestCase(41, 2, ComboStage.Initial, TestName = "The same skill again")]
    [TestCase(50, 0, ComboStage.Initial, TestName = "A skill without a step")]
    [TestCase(19, 1, ComboStage.Skill1Used, TestName = "A first skill again")]
    public void WrongThirdSkillStartsOver(int skillNumber, int step, ComboStage expected)
    {
        var combo = new ComboStateMachine(new ManualClock());
        combo.RegisterSkill(19, 1);
        combo.RegisterSkill(41, 2);

        Assert.That(combo.RegisterSkill(skillNumber, step), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(expected));
    }

    [Test]
    public void SecondStepAloneStartsNothing()
    {
        var combo = new ComboStateMachine(new ManualClock());

        Assert.That(combo.RegisterSkill(41, 2), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Initial));
    }

    [TestCase(3000, 3000, true)]
    [TestCase(3001, 0, false)]
    [TestCase(0, 3001, false)]
    public void EachPauseLastsThreeSecondsAtMost(int firstPause, int secondPause, bool expected)
    {
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);
        combo.RegisterSkill(19, 1);
        clock.Advance(firstPause);
        combo.RegisterSkill(41, 2);
        clock.Advance(secondPause);

        Assert.That(combo.RegisterSkill(42, 2), Is.EqualTo(expected));
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Initial));
    }

    [Test]
    public void FirstSkillAfterALongPauseStartsANewCombo()
    {
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);
        combo.RegisterSkill(19, 1);
        combo.RegisterSkill(41, 2);
        clock.Advance(5000);

        Assert.That(combo.RegisterSkill(20, 1), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Skill1Used));
    }

    [Test]
    public void PauseCountsWhenTheClockIsSetBack()
    {
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);
        combo.RegisterSkill(19, 1);
        combo.RegisterSkill(41, 2);
        clock.Shift = TimeSpan.FromMinutes(-1);
        clock.Advance(3001);

        Assert.That(combo.RegisterSkill(42, 2), Is.False);
    }

    /// <summary>Looks at the skills before each skill, instead of keeping a state.</summary>
    [Test]
    public void RandomSkillsAreACombosExactlyWhenTheLastThreeFit()
    {
        var input = new Random(12);
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);
        var history = new List<(int Skill, int Step, int Pause)>();
        var found = 0;
        for (var i = 0; i < 50_000; i++)
        {
            var step = input.Next(3);
            var next = (Skill: (step * 10) + input.Next(3), Step: step, Pause: input.Next(3200));
            history.Add(next);
            clock.Advance(next.Pause);
            var expected = history.Count >= 3
                && history[^3].Step == 1 && history[^2].Step == 2 && next.Step == 2
                && history[^2].Skill != next.Skill && history[^2].Pause <= 3000 && next.Pause <= 3000;

            Assert.That(combo.RegisterSkill(next.Skill, next.Step), Is.EqualTo(expected));
            found += expected ? 1 : 0;
        }

        Assert.That(found, Is.GreaterThan(500));
    }
}
