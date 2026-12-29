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

    [TestCase(41, 2, TestName = "The same skill again")]
    [TestCase(50, 0, TestName = "A skill without a step")]
    [TestCase(19, 1, TestName = "A first skill again")]
    public void WrongThirdSkillEndsTheCombo(int skillNumber, int step)
    {
        var combo = new ComboStateMachine(new ManualClock());
        combo.RegisterSkill(19, 1);
        combo.RegisterSkill(41, 2);

        Assert.That(combo.RegisterSkill(skillNumber, step), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Initial));
    }

    [Test]
    public void SecondStepAloneStartsNothing()
    {
        var combo = new ComboStateMachine(new ManualClock());

        Assert.That(combo.RegisterSkill(41, 2), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Initial));
    }

    [TestCase(1500, 1500, true)]
    [TestCase(3000, 3000, false)]
    [TestCase(3001, 0, false)]
    [TestCase(0, 3001, false)]
    public void TotalWindowLastsThreeSecondsAtMost(int firstPause, int secondPause, bool expected)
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

    [TestCase(19, 0)]
    [TestCase(20, 0)]
    [TestCase(20, 5000)]
    public void SecondFirstSkillOnlyEndsTheComboAndTheThirdStartsANewOne(int skillNumber, int pause)
    {
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);
        combo.RegisterSkill(19, 1);
        clock.Advance(pause);

        Assert.That(combo.RegisterSkill(skillNumber, 1), Is.False);
        Assert.That(combo.Stage, Is.EqualTo(ComboStage.Initial));
        Assert.That(combo.RegisterSkill(skillNumber, 1), Is.False);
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

    /// <summary>Collects the skills which fit so far, and starts with an empty list after each one which doesn't.</summary>
    [Test]
    public void RandomSkillsAreACombosExactlyWhenThreeInARowFit()
    {
        var input = new Random(12);
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);
        var fitting = new List<int>();
        var totalElapsed = 0;
        var found = 0;
        for (var i = 0; i < 50_000; i++)
        {
            var step = input.Next(3);
            var skill = (step * 10) + input.Next(3);
            var pause = input.Next(3200);
            clock.Advance(pause);
            totalElapsed += pause;
            var fits = fitting.Count == 0 ? step == 1 : step == 2 && totalElapsed <= 3000 && !fitting.Contains(skill);
            if (fitting.Count == 0 && step == 1)
            {
                totalElapsed = 0;
            }

            fitting.Add(skill);
            var expected = fits && fitting.Count == 3 && skill != ComboStateMachine.StrikeOfDestructionSkillNumber;

            Assert.That(combo.RegisterSkill(skill, step), Is.EqualTo(expected));
            if (!fits || expected)
            {
                fitting.Clear();
            }

            Assert.That((int)combo.Stage, Is.EqualTo(fitting.Count));
            found += expected ? 1 : 0;
        }

        Assert.That(found, Is.GreaterThan(200));
    }
}
