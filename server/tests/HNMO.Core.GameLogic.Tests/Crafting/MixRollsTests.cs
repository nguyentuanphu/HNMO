// <copyright file="MixRollsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.GameLogic.Crafting;

namespace HNMO.GameLogic.Tests.Crafting;

using static SocketElement;

/// <summary>Tests the rolls after the main roll of a combination.</summary>
[TestFixture]
internal class MixRollsTests
{
    /// <summary>A failure rolls a level in 0..Level-1 and rolls skill loss while preserving luck, from +4 on.</summary>
    [Test]
    public void FailureOfAChaosWeapon()
    {
        var all = new ScriptedRandomSource(2, 1);
        Assert.That(new ItemDowngrade(6, true, true).Apply(all), Is.EqualTo(new ItemDowngrade(2, false, true)));
        Assert.That(all.Draws, Is.EqualTo(new[] { "int 0..6", "int 0..2" }));

        Assert.That(new ItemDowngrade(4, true, true).Apply(new ScriptedRandomSource(1, 0)), Is.EqualTo(new ItemDowngrade(1, true, true)));
        Assert.That(new ItemDowngrade(4, true, true).Apply(new ScriptedRandomSource(1, 1)), Is.EqualTo(new ItemDowngrade(1, false, true)));

        var plain = new ScriptedRandomSource(1);
        Assert.That(new ItemDowngrade(9, false, false).Apply(plain), Is.EqualTo(new ItemDowngrade(1, false, false)));
        Assert.That(plain.Draws, Is.EqualTo(new[] { "int 0..9" }));

        var low = new ScriptedRandomSource();
        Assert.That(new ItemDowngrade(3, true, true).Apply(low), Is.EqualTo(new ItemDowngrade(3, true, true)));
        Assert.That(low.Draws, Is.Empty);

        var exc = new ScriptedRandomSource(2, 1);
        Assert.That(new ItemDowngrade(6, true, true, IsExcellent: true, OptionLevel: 2).Apply(exc), Is.EqualTo(new ItemDowngrade(2, true, true, true, 1)));
        Assert.That(exc.Draws, Is.EqualTo(new[] { "int 0..6", "int 0..2" }));

        var third = new ScriptedRandomSource(2, 3);
        Assert.That(ItemDowngrade.ApplyThirdWings(9, third), Is.EqualTo(7));
        Assert.That(ItemDowngrade.ApplyThirdWings(2, third), Is.EqualTo(0));
        Assert.That(third.Draws, Is.EqualTo(new[] { "int 2..4", "int 2..4" }));
    }

    /// <summary>With 59 percent, luck has 15 and the skill 17 percent. Rolls are strictly below the percentage.</summary>
    [Test]
    public void LuckAndSkillOfAChaosWeapon()
    {
        var random = new ScriptedRandomSource(14, 15, 16, 17);
        Assert.That(ChaosWeaponRolls.RollLuck(59, random), Is.True);
        Assert.That(ChaosWeaponRolls.RollLuck(59, random), Is.False);
        Assert.That(ChaosWeaponRolls.RollSkill(59, random), Is.True);
        Assert.That(ChaosWeaponRolls.RollSkill(59, random), Is.False);
        Assert.That(random.Draws, Is.All.EqualTo("int 0..100"));
    }

    /// <summary>The first draw selects the level of the option, the second one decides if the weapon gets it.</summary>
    /// <param name="draw">The first draw.</param>
    /// <param name="roll">The second draw.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(0, 13, 3)]
    [TestCase(0, 14, 0)]
    [TestCase(1, 17, 2)]
    [TestCase(1, 18, 0)]
    [TestCase(2, 21, 1)]
    [TestCase(2, 22, 0)]
    public void OptionOfAChaosWeapon(int draw, int roll, int expected)
    {
        var random = new ScriptedRandomSource(draw, roll);
        Assert.That(ChaosWeaponRolls.RollOptionLevel(50, random), Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..3", "int 0..100" }));
    }

    /// <summary>The option of second wings has 20, 10 or 4 percent (CRAFT-WINGS2-001).</summary>
    /// <param name="draw">The first draw.</param>
    /// <param name="roll">The second draw.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(0, 19, 1)]
    [TestCase(0, 20, 0)]
    [TestCase(1, 9, 2)]
    [TestCase(1, 10, 0)]
    [TestCase(2, 3, 3)]
    [TestCase(2, 4, 0)]
    public void OptionOfSecondWings(int draw, int roll, int expected)
    {
        var random = new ScriptedRandomSource(draw, roll, 1);
        Assert.That(WingRolls.RollSecondWingOption(2, random), Is.EqualTo(expected == 0 ? null : ((int, int)?)(expected, 1)));
        Assert.That(random.Draws, Is.EqualTo(expected == 0 ? ["int 0..3", "int 0..100"] : new[] { "int 0..3", "int 0..100", "int 0..2" }));
    }

    /// <summary>The draw selects one of the first two options, even if there are more.</summary>
    [Test]
    public void SecondWingsWithManyOptions()
    {
        var random = new ScriptedRandomSource(0, 0, 1);
        Assert.That(WingRolls.RollSecondWingOption(5, random), Is.EqualTo((1, 1)));
        Assert.That(random.Draws[2], Is.EqualTo("int 0..2"));
    }

    /// <summary>With a single option there is no draw to select it.</summary>
    [Test]
    public void SecondWingsWithASingleOption()
    {
        var random = new ScriptedRandomSource(0, 0);
        Assert.That(WingRolls.RollSecondWingOption(1, random), Is.EqualTo((1, 0)));
        Assert.That(random.Draws, Has.Count.EqualTo(2));
    }

    /// <summary>The first draw for third wings can mean no option without another draw (CRAFT-WINGS3-001).</summary>
    [Test]
    public void ThirdWingsWithoutOption()
    {
        var random = new ScriptedRandomSource(0);
        Assert.That(WingRolls.RollThirdWingOption(random), Is.Null);
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..4" }));
    }

    /// <summary>The option of third wings has 12, 6 or 3 percent, then a type, then 40 or 30 percent for damage or defense.</summary>
    /// <param name="draw">The first draw.</param>
    /// <param name="roll">The second draw.</param>
    /// <param name="type">The draw for the type.</param>
    /// <param name="additional">The last draw.</param>
    /// <param name="expected">The expected level.</param>
    /// <param name="isAdditional">The expected kind.</param>
    [TestCase(1, 11, 1, 39, 1, true)]
    [TestCase(1, 11, 1, 40, 1, false)]
    [TestCase(2, 5, 0, 29, 2, true)]
    [TestCase(3, 2, 0, 30, 3, false)]
    public void OptionOfThirdWings(int draw, int roll, int type, int additional, int expected, bool isAdditional)
    {
        var random = new ScriptedRandomSource(draw, roll, type, additional);
        Assert.That(WingRolls.RollThirdWingOption(random), Is.EqualTo(new ThirdWingNormalOption(expected, type == 1, isAdditional)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..4", "int 0..100", "int 0..2", "int 0..100" }));
    }

    /// <summary>At or above the chance, third wings get no option.</summary>
    /// <param name="draw">The first draw.</param>
    /// <param name="roll">The second draw.</param>
    [TestCase(1, 12)]
    [TestCase(2, 6)]
    [TestCase(3, 3)]
    public void ThirdWingsMissTheOption(int draw, int roll) => Assert.That(WingRolls.RollThirdWingOption(new ScriptedRandomSource(draw, roll)), Is.Null);

    /// <summary>The special option has 4, 2, 7 or 7 percent (CRAFT-WINGS3-001).</summary>
    /// <param name="draw">The first draw.</param>
    /// <param name="roll">The highest second draw which wins.</param>
    /// <param name="expected">The expected option.</param>
    [TestCase(0, 3, ThirdWingOption.IgnoreDefense)]
    [TestCase(1, 1, ThirdWingOption.ReflectDamage)]
    [TestCase(2, 6, ThirdWingOption.RestoreHealth)]
    [TestCase(3, 6, ThirdWingOption.RestoreMana)]
    public void SpecialOptionOfThirdWings(int draw, int roll, ThirdWingOption expected)
    {
        var random = new ScriptedRandomSource(draw, roll);
        Assert.That(WingRolls.RollThirdWingSpecialOption(random), Is.EqualTo(expected));
        Assert.That(WingRolls.RollThirdWingSpecialOption(new ScriptedRandomSource(draw, roll + 1)), Is.EqualTo(ThirdWingOption.None));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..4", "int 0..100" }));
    }

    /// <summary>A Dinorant gets one option with 30 percent and then another one with 20.</summary>
    /// <param name="script">The draws.</param>
    /// <param name="expected">The expected options.</param>
    [TestCase(new[] { 30.0 }, new string[0])]
    [TestCase(new[] { 29.0, 2, 20 }, new[] { "c" })]
    [TestCase(new[] { 29.0, 2, 19, 0 }, new[] { "c", "a" })]
    [TestCase(new[] { 29.0, 2, 19, 2 }, new[] { "c" })]
    public void Dinorant(double[] script, string[] expected)
    {
        var random = new ScriptedRandomSource(script);
        Assert.That(DinorantRolls.RollOptions(["a", "b", "c"], random), Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..100", "int 0..3", "int 0..100", "int 0..3" }.Take(script.Length)));
    }

    /// <summary>Both chances are drawn, but there is nothing to select.</summary>
    [Test]
    public void DinorantWithoutPossibleOptions()
    {
        var random = new ScriptedRandomSource(0, 0);
        Assert.That(DinorantRolls.RollOptions(Array.Empty<string>(), random), Is.Empty);
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..100", "int 0..100" }));
    }

    /// <summary>Each item has its own draw for a refine stone.</summary>
    [Test]
    public void RefineStones()
    {
        var random = new ScriptedRandomSource(49, 50, 0, 19, 20);
        Assert.That(HarmonyStones.RollHigherStones(3, random), Is.EqualTo(2));
        Assert.That(HarmonyStones.RollLowerStones(2, random), Is.EqualTo(1));
        Assert.That(random.Draws, Has.Count.EqualTo(5).And.All.EqualTo("int 0..100"));
    }

    /// <summary>Seed and sphere decide about the number of the seed sphere (CRAFT-SEEDSPHERE-001).</summary>
    /// <param name="seed">The number of the seed.</param>
    /// <param name="sphere">The number of the sphere.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(62, 73, 120)]
    [TestCase(60, 70, 100)]
    [TestCase(65, 74, 129)]
    public void SeedSpheres(int seed, int sphere, int expected) => Assert.That(SocketRules.GetSeedSphereNumber(seed, sphere), Is.EqualTo(expected));

    /// <summary>Only an existing, empty socket takes a seed sphere, and only a filled one gives it back (SOCKET-VALIDATE-MIX-001).</summary>
    /// <param name="slot">The socket.</param>
    /// <param name="canMount">The expected answer for mounting.</param>
    /// <param name="canRemove">The expected answer for removing.</param>
    [TestCase(0, false, true)]
    [TestCase(1, true, false)]
    [TestCase(2, true, false)]
    [TestCase(3, false, false)]
    [TestCase(-1, false, false)]
    public void Sockets(int slot, bool canMount, bool canRemove)
    {
        Assert.That(SocketRules.CanMount([Fire, None, None], slot), Is.EqualTo(canMount));
        Assert.That(SocketRules.CanRemove([Fire, None, None], slot), Is.EqualTo(canRemove));
    }

    /// <summary>Two orders of elements give weapons a bonus, two others armor.</summary>
    /// <param name="isWeapon">If set to <c>true</c>, the item is a weapon.</param>
    /// <param name="sockets">The elements.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(true, new[] { Fire, Lightning, Ice }, true)]
    [TestCase(true, new[] { Lightning, Ice, Fire, Fire, None }, true)]
    [TestCase(true, new[] { Ice, Fire, Lightning }, false)]
    [TestCase(true, new[] { Water, Earth, Wind }, false)]
    [TestCase(true, new[] { None, Fire, Lightning, Ice }, false)]
    [TestCase(true, new[] { Fire, Lightning }, false)]
    [TestCase(false, new[] { Water, Earth, Wind }, true)]
    [TestCase(false, new[] { Earth, Wind, Water }, true)]
    [TestCase(false, new[] { Wind, Water, Earth }, false)]
    [TestCase(false, new[] { Fire, Lightning, Ice }, false)]
    public void BonusCombinations(bool isWeapon, SocketElement[] sockets, bool expected)
        => Assert.That(SocketRules.HasBonusCombination(isWeapon, sockets), Is.EqualTo(expected));

    /// <summary>A completed order has 30 percent for the bonus. Without it, there is no draw (CRAFT-MOUNT-SEED-001).</summary>
    [Test]
    public void BonusRoll()
    {
        var random = new ScriptedRandomSource(29, 30);
        SocketElement[] complete = [Fire, Lightning, Ice, None, None];
        Assert.That(SocketRules.RollBonus(true, complete, 2, random), Is.True);
        Assert.That(SocketRules.RollBonus(true, complete, 0, random), Is.False);
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..100", "int 0..100" }));
        Assert.That(SocketRules.RollBonus(true, complete, 3, random), Is.False);
        Assert.That(SocketRules.RollBonus(false, complete, 2, random), Is.False);
        Assert.That(random.Draws, Has.Count.EqualTo(2));
    }
}
