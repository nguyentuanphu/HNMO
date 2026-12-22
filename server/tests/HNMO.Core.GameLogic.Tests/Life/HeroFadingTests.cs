// <copyright file="HeroFadingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;

/// <summary>
/// Tests how the hero states end. There is no realm switch.
/// </summary>
[TestFixture]
internal class HeroFadingTests
{
    [Test]
    public void NumbersOfTheStates()
    {
        HeroState[] states =
        [
            HeroState.New, HeroState.Hero, HeroState.LightHero, HeroState.Normal,
            HeroState.PlayerKillWarning, HeroState.PlayerKiller1stStage, HeroState.PlayerKiller2ndStage,
        ];

        Assert.That(states.Select(state => (int)state), Is.EqualTo(Enumerable.Range(0, 7)));
        Assert.That(Enum.GetValues<HeroState>(), Has.Length.EqualTo(7));
    }

    [TestCase(HeroState.Hero, 3600, 3599, HeroState.Hero, 1)]
    [TestCase(HeroState.Hero, 10, 10, HeroState.LightHero, 3600)]
    [TestCase(HeroState.Hero, 10, 15, HeroState.LightHero, 3595)]
    [TestCase(HeroState.LightHero, 10, 9, HeroState.LightHero, 1)]
    [TestCase(HeroState.LightHero, 10, 15, HeroState.Normal, 0)]
    [TestCase(HeroState.Hero, 10, 4000, HeroState.LightHero, -390, TestName = "One state per call")]
    public void HeroesFade(HeroState state, int remaining, int seconds, HeroState expectedState, int expectedRemaining)
    {
        Assert.That(HeroFading.Elapse(new(state, remaining, 2), seconds), Is.EqualTo(new HeroStatus(expectedState, expectedRemaining, 2)));
    }

    [Test]
    public void OthersDoNotFade([Values(HeroState.New, HeroState.Normal, HeroState.PlayerKillWarning, HeroState.PlayerKiller1stStage, HeroState.PlayerKiller2ndStage)] HeroState state)
    {
        var status = new HeroStatus(state, 10, 2);

        Assert.That(HeroFading.Elapse(status, 15), Is.EqualTo(status));
    }

    [Test]
    public void RandomTicksTakeTwoHoursInTotal()
    {
        var random = new Random(605);
        for (var run = 0; run < 200; run++)
        {
            var status = new HeroStatus(HeroState.Hero, HeroFading.StateSeconds);
            var elapsed = 0;
            while (status.State != HeroState.Normal)
            {
                Assert.That(elapsed, Is.LessThan(7200));
                Assert.That(status.State, Is.EqualTo(elapsed < 3600 ? HeroState.Hero : HeroState.LightHero));
                var seconds = random.Next(1, 400);
                elapsed += seconds;
                status = HeroFading.Elapse(status, seconds);
            }

            Assert.That(elapsed, Is.GreaterThanOrEqualTo(7200));
        }
    }
}
