// <copyright file="FruitUseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Consumption;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the fruits which change the stats of a character.</summary>
[TestFixture]
internal class FruitUseTests : ConsumptionTestBase
{
    /// <summary>Points are added. At first it always works (FRUIT-ADD-001).</summary>
    [Test]
    public async Task AddAsync()
    {
        await this.PrepareAsync([82], 400, 100).ConfigureAwait(false);
        this.Player.SelectedCharacter!.UsedFruitPoints = 10;
        Assert.That(await this.UseAsync(usage: FruitUsage.AddPoints).ConfigureAwait(false), Is.EqualTo(new[] { "PlusSuccess 2 Base Strength", "removed 12" }));
        this.AssertPoints(102, 12, 0, 0);
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..101" }));
    }

    /// <summary>Points are taken away, but not more than the player has won (FRUIT-REM-CLAMP-001).</summary>
    [Test]
    public async Task RemoveAsync()
    {
        await this.PrepareAsync([99], 100, 21).ConfigureAwait(false);
        Assert.That(await this.UseAsync(usage: FruitUsage.RemovePoints).ConfigureAwait(false), Is.EqualTo(new[] { "MinusSuccess 1 Base Strength", "removed 12" }));
        this.AssertPoints(20, 0, 1, 1);
    }

    /// <summary>A failure uses up the fruit.</summary>
    /// <param name="usage">What it has to do.</param>
    /// <param name="expected">What the client is told.</param>
    [TestCase(FruitUsage.AddPoints, "PlusFailed")]
    [TestCase(FruitUsage.RemovePoints, "MinusFailed")]
    public async Task FailedAsync(FruitUsage usage, string expected)
    {
        await this.PrepareAsync([99], 100, 100).ConfigureAwait(false);
        (this.Player.SelectedCharacter!.UsedFruitPoints, this.Player.SelectedCharacter.UsedNegFruitPoints) = (21, 21);
        Assert.That(await this.UseAsync(usage: usage).ConfigureAwait(false), Is.EqualTo(new[] { $"{expected} 0 Base Strength", "removed 12" }));
        this.AssertPoints(100, 21, 21, 0);
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..100" }));
    }

    /// <summary>The fruit is kept, and the client learns why.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="usage">What it has to do.</param>
    /// <param name="expected">What the client is told; <c>null</c> for nothing.</param>
    [TestCase("level", FruitUsage.AddPoints, "PlusPrevented 0 Base Strength")]
    [TestCase("level", FruitUsage.RemovePoints, "MinusPrevented 0 Base Strength")]
    [TestCase("worn", FruitUsage.AddPoints, "PreventedByEquippedItems 0 Base Strength")]
    [TestCase("worn", FruitUsage.RemovePoints, "PreventedByEquippedItems 0 Base Strength")]
    [TestCase("maximum", FruitUsage.AddPoints, "PlusPreventedByMaximum 0 Base Strength")]
    [TestCase("maximum", FruitUsage.RemovePoints, "MinusPreventedByMaximum 0 Base Strength")]
    [TestCase("start", FruitUsage.RemovePoints, "MinusPreventedByDefault 0 Base Strength")]
    [TestCase("fruit", FruitUsage.AddPoints, "PlusPrevented 0 Base Leadership")]
    [TestCase("class", FruitUsage.AddPoints, "PlusPrevented 0 Base Leadership")]
    [TestCase("choice", FruitUsage.Undefined, null)]
    [TestCase("dead", FruitUsage.AddPoints, null)]
    public async Task RejectedAsync(string reason, FruitUsage usage, string? expected)
    {
        await this.PrepareAsync([2], reason == "level" ? 9 : 100, reason == "start" ? 20 : 100, reason switch { "fruit" => 5, "class" => 4, _ => 3 }).ConfigureAwait(false);
        var used = reason == "maximum" ? 22 : 0;
        (this.Player.SelectedCharacter!.UsedFruitPoints, this.Player.SelectedCharacter.UsedNegFruitPoints) = (used, used);
        if (reason == "worn")
        {
            await this.AddAsync(0, this.Kind(0)).ConfigureAwait(false);
        }
        else if (reason == "dead")
        {
            await this.KillAsync().ConfigureAwait(false);
            this.Random.Draws.Clear();
        }

        Assert.That(await this.UseAsync(usage: usage).ConfigureAwait(false), Is.EqualTo(expected is null ? ["not used"] : new[] { expected, "not used" }));
        this.AssertPoints(reason == "start" ? 20 : 100, used, used, 0);
        Assert.That((this.At(Bag)!.Durability, this.Random.Draws.Count), Is.EqualTo((1.0, 0)));
    }

    /// <summary>Each class has its own maximum: 127, 100 or 115 points at level 400.</summary>
    /// <param name="calculation">The calculation of the class.</param>
    /// <param name="maximum">The maximum.</param>
    [TestCase(FruitCalculationStrategy.Default, 127)]
    [TestCase(FruitCalculationStrategy.MagicGladiator, 100)]
    [TestCase(FruitCalculationStrategy.DarkLord, 115)]
    public async Task ClassesAsync(FruitCalculationStrategy calculation, int maximum)
    {
        this.World.Class.FruitCalculation = calculation;
        await this.PrepareAsync([0, 100], 400, 100).ConfigureAwait(false);
        this.Player.SelectedCharacter!.UsedFruitPoints = maximum - 1;
        Assert.That((await this.UseAsync(usage: FruitUsage.AddPoints).ConfigureAwait(false))[0], Is.EqualTo("PlusSuccess 1 Base Strength"));
    }

    /// <summary>Unconfirmed: the level of the fruit decides which stat it changes.</summary>
    /// <param name="level">The level of the fruit.</param>
    /// <param name="stat">The stat.</param>
    [TestCase(0, "Base Energy")]
    [TestCase(1, "Base Vitality")]
    [TestCase(2, "Base Agility")]
    [TestCase(3, "Base Strength")]
    [TestCase(4, "Base Leadership")]
    public async Task StatsAsync(byte level, string stat)
    {
        AttributeDefinition[] all = [Stats.BaseEnergy, Stats.BaseVitality, Stats.BaseAgility, Stats.BaseStrength, Stats.BaseLeadership];
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition { Id = Guid.NewGuid(), Attribute = ModelBuilder.Stored(Stats.BaseLeadership), BaseValue = 25 });
        await this.PrepareAsync([0], 100, 100, level).ConfigureAwait(false);
        Assert.That((await this.UseAsync(usage: FruitUsage.AddPoints).ConfigureAwait(false))[0], Is.EqualTo($"PlusSuccess 1 {stat}"));
        Assert.That(all.Select(x => this.Player.Attributes![x]), Is.EqualTo(all.Select((_, i) => i == level ? 101 : 100)));
    }

    private async Task PrepareAsync(double[] script, float level, float stat, int fruitLevel = 3)
    {
        foreach (var attribute in new[] { Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy })
        {
            this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition { Id = Guid.NewGuid(), Attribute = ModelBuilder.Stored(attribute), BaseValue = 20 });
        }

        await this.EnterAsync(script, (Stats.Level, level), (Stats.BaseStrength, stat), (Stats.BaseAgility, stat), (Stats.BaseVitality, stat), (Stats.BaseEnergy, stat), (Stats.BaseLeadership, stat)).ConfigureAwait(false);
        (await this.AddAsync(Bag, this.Usable(13, 15)).ConfigureAwait(false)).Level = (byte)fruitLevel;
    }

    private void AssertPoints(float strength, int used, int usedNegative, int free)
    {
        var character = this.Player.SelectedCharacter!;
        Assert.That((this.Player.Attributes![Stats.BaseStrength], character.UsedFruitPoints, character.UsedNegFruitPoints, character.LevelUpPoints), Is.EqualTo((strength, used, usedNegative, free)));
    }
}
