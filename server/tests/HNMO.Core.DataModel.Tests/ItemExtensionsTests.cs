// <copyright file="ItemExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests the rules which follow from an item and its definition.
/// </summary>
[TestFixture]
internal class ItemExtensionsTests
{
    [TearDown]
    public void ResetStackLimit() => ItemExtensions.StackLimit = null;

    /// <summary>DM-007, DM-008 and each limit from both sides.</summary>
    /// <param name="group">The group.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="maximumLevel">The highest level.</param>
    /// <param name="durability">The durability.</param>
    /// <param name="slotCount">The number of slots.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(12, 3, 2, 15, 200, 1, true)]
    [TestCase(12, 3, 2, 15, 199, 1, false)]
    [TestCase(14, 2, 2, 15, 220, 1, false)]
    [TestCase(13, 2, 2, 15, 220, 0, false)]
    [TestCase(13, 2, 2, 11, 200, 2, true)]
    [TestCase(13, 2, 2, 10, 200, 1, false)]
    [TestCase(13, 1, 2, 11, 200, 1, false)]
    [TestCase(13, 2, 1, 11, 200, 1, false)]
    [TestCase(11, 2, 2, 11, 200, 1, false)]
    public void WingsAreRecognizedByTheirDefinition(byte group, byte width, byte height, byte maximumLevel, byte durability, int slotCount, bool expected)
    {
        var definition = new ItemDefinition
        {
            Group = group,
            Width = width,
            Height = height,
            MaximumItemLevel = maximumLevel,
            Durability = durability,
            ItemSlot = new TestSlotType(Enumerable.Range(7, slotCount).ToArray()),
        };

        Assert.That(definition.IsWing(), Is.EqualTo(expected));
        Assert.That(new Item { Definition = definition }.IsWing(), Is.EqualTo(expected));

        definition.ItemSlot = null;
        Assert.That(definition.IsWing(), Is.False);
    }

    /// <summary>DM-009.</summary>
    /// <param name="formula">The formula for the experience.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase("level * 100", true)]
    [TestCase("", true)]
    [TestCase(null, false)]
    public void PetsWithAFormulaCanBeTrained(string? formula, bool expected)
    {
        var definition = new ItemDefinition { PetExperienceFormula = formula };

        Assert.That(definition.IsTrainablePet(), Is.EqualTo(expected));
        Assert.That(new Item { Definition = definition }.IsTrainablePet(), Is.EqualTo(expected));
    }

    /// <summary>DM-010.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(13, 5, true)]
    [TestCase(13, 4, false)]
    [TestCase(12, 5, false)]
    public void DarkRavenHasItsOwnNumber(byte group, short number, bool expected)
    {
        Assert.That(new Item { Definition = new() { Group = group, Number = number } }.IsDarkRaven(), Is.EqualTo(expected));
    }

    /// <summary>DM-011.</summary>
    /// <param name="level">The level of the pet.</param>
    /// <param name="leadership">The expected requirement.</param>
    [TestCase(0, 185)]
    [TestCase(1, 200)]
    [TestCase(10, 335)]
    [TestCase(50, 935)]
    public void DarkRavenRequiresLeadershipByLevel(int level, int leadership)
    {
        Assert.That(new Item().GetDarkRavenLeadershipRequirement(level), Is.EqualTo(leadership));
    }

    /// <summary>The cases without a definition of DM-008, DM-010, DM-012 and DM-015.</summary>
    [Test]
    public void ItemWithoutDefinitionHasNoAbilities()
    {
        var item = new Item();

        Assert.That(
            new[] { item.IsWing(), item.IsTrainablePet(), item.IsDarkRaven(), item.IsWearable(), item.CanHaveSkill(), item.CanBeRepaired(), item.IsStackable(), item.CanLevelBeUpgraded() },
            Is.All.False);
        Assert.That(((ItemDefinition)null!).IsWing(), Is.False);
        Assert.That(((ItemDefinition)null!).IsTrainablePet(), Is.False);

        ItemExtensions.StackLimit = _ => 7;
        Assert.That(item.MaximumStackSize(), Is.EqualTo(1));
    }

    /// <summary>DM-012, DM-013 and DM-014.</summary>
    /// <param name="wearable">Whether the item has a slot.</param>
    /// <param name="skill">Whether the definition has a skill.</param>
    /// <param name="classes">The number of qualified classes.</param>
    /// <param name="repairable">Whether the definition allows repairs.</param>
    /// <param name="canHaveSkill">Whether the item can have a skill.</param>
    /// <param name="canBeRepaired">Whether the item can be repaired.</param>
    [TestCase(true, true, 1, true, true, true)]
    [TestCase(true, true, 2, false, true, false)]
    [TestCase(true, true, 0, true, false, true)]
    [TestCase(true, false, 1, true, false, true)]
    [TestCase(false, true, 2, true, false, false)]
    [TestCase(false, false, 0, false, false, false)]
    public void SlotAllowsSkillAndRepair(bool wearable, bool skill, int classes, bool repairable, bool canHaveSkill, bool canBeRepaired)
    {
        var item = new Item
        {
            Definition = new TestItemDefinition(Enumerable.Range(0, classes).Select(_ => new CharacterClass()).ToArray())
            {
                ItemSlot = wearable ? new TestSlotType(0) : null,
                Skill = skill ? new Skill() : null,
                IsRepairable = repairable,
            },
        };

        Assert.That(item.IsWearable(), Is.EqualTo(wearable));
        Assert.That(item.CanHaveSkill(), Is.EqualTo(canHaveSkill));
        Assert.That(item.CanBeRepaired(), Is.EqualTo(canBeRepaired));
    }

    /// <summary>DM-015.</summary>
    /// <param name="durability">The durability of the definition.</param>
    /// <param name="expected">The expected size of a stack.</param>
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [TestCase(3, 3)]
    [TestCase(255, 255)]
    public void DurabilityOfTheDefinitionIsTheStackSize(byte durability, int expected)
    {
        Assert.That(new Item { Definition = new() { Durability = durability } }.MaximumStackSize(), Is.EqualTo(expected));
    }

    /// <summary>DM-016.</summary>
    /// <param name="limit">The result of the function.</param>
    /// <param name="expected">The expected size of a stack.</param>
    [TestCase(999, 255)]
    [TestCase(140, 140)]
    [TestCase(0, 1)]
    [TestCase(-5, 1)]
    [TestCase(null, 10)]
    public void StackLimitReplacesTheDurability(int? limit, int expected)
    {
        var item = new Item { Definition = new() { Durability = 10 } };
        Item? asked = null;
        ItemExtensions.StackLimit = x =>
        {
            asked = x;
            return limit;
        };

        Assert.That(item.MaximumStackSize(), Is.EqualTo(expected));
        Assert.That(asked, Is.SameAs(item));
    }

    /// <summary>DM-017.</summary>
    /// <param name="wearable">Whether the item has a slot.</param>
    /// <param name="durability">The durability of the definition.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(false, 3, true)]
    [TestCase(false, 2, true)]
    [TestCase(false, 1, false)]
    [TestCase(true, 255, false)]
    public void OnlyItemsWithoutSlotAreStackable(bool wearable, byte durability, bool expected)
    {
        var item = new Item { Definition = new() { Durability = durability, ItemSlot = wearable ? new() : null } };
        Assert.That(item.IsStackable(), Is.EqualTo(expected));
    }

    /// <summary>DM-018.</summary>
    /// <param name="sameDefinition">Whether both have the same definition.</param>
    /// <param name="level">The level of the first item.</param>
    /// <param name="otherLevel">The level of the second item.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(true, 3, 3, true)]
    [TestCase(true, 3, 4, false)]
    [TestCase(false, 3, 3, false)]
    public void SameItemsHaveTheSameDefinitionAndLevel(bool sameDefinition, byte level, byte otherLevel, bool expected)
    {
        var definition = new ItemDefinition { Group = 7, Number = 8 };
        var item = new Item { Definition = definition, Level = level };
        var other = new Item { Definition = sameDefinition ? definition : new() { Group = 7, Number = 8 }, Level = otherLevel };

        Assert.That(item.IsSameItemAs(other), Is.EqualTo(expected));
    }

    [Test]
    public void DefinitionsAreComparedByReference()
    {
        var item = new Item { Definition = new AlwaysEqualDefinition() };

        Assert.That(item.IsSameItemAs(new() { Definition = new AlwaysEqualDefinition() }), Is.False);
        Assert.That(item.IsSameItemAs(new() { Definition = item.Definition }), Is.True);
        Assert.That(new Item().IsSameItemAs(new()), Is.True);
        Assert.That(new Item().IsSameItemAs(item), Is.False);
        Assert.That(item.IsSameItemAs(new()), Is.False);
    }

    /// <summary>DM-019 and DM-020, also with parts of pieces.</summary>
    /// <param name="pieces">The moved pieces.</param>
    /// <param name="otherPieces">The pieces on the stack.</param>
    /// <param name="completely">Whether all pieces fit.</param>
    /// <param name="partially">Whether at least one piece fits.</param>
    [TestCase(4, 6, true, true)]
    [TestCase(5, 6, false, true)]
    [TestCase(1, 9, true, true)]
    [TestCase(1, 10, false, false)]
    [TestCase(4.6, 5.5, false, true)]
    [TestCase(4.5, 5.5, true, true)]
    [TestCase(1, 9.5, false, true)]
    public void StackTakesPiecesUntilItIsFull(double pieces, double otherPieces, bool completely, bool partially)
    {
        var definition = new ItemDefinition { Durability = 10 };
        var item = new Item { Definition = definition, Durability = pieces };
        var other = new Item { Definition = definition, Durability = otherPieces };

        Assert.That(item.CanCompletelyStackOn(other), Is.EqualTo(completely));
        Assert.That(item.CanPartiallyStackOn(other), Is.EqualTo(partially));
    }

    [Test]
    public void LimitOfTheTargetCounts()
    {
        var definition = new ItemDefinition();
        var item = new Item { Definition = definition, Durability = 3 };
        var other = new Item { Definition = definition, Durability = 3 };
        ItemExtensions.StackLimit = x => x == other ? 5 : 100;

        Assert.That(item.CanCompletelyStackOn(other), Is.False);
        Assert.That(other.CanCompletelyStackOn(item), Is.True);

        item.Durability = other.Durability = 5;
        Assert.That(item.CanPartiallyStackOn(other), Is.False);
        Assert.That(other.CanPartiallyStackOn(item), Is.True);
    }

    [Test]
    public void StackingFollowsItsRulesForAnyItems()
    {
        var input = new Random(11);
        var definitions = new[] { 0, 1, 2, 5, 255 }
            .SelectMany(x => new[] { new ItemDefinition { Durability = (byte)x }, new ItemDefinition { Durability = (byte)x, ItemSlot = new() } })
            .ToArray();
        var stacked = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var limit = input.Next(4) == 0 ? input.Next(-2, 300) : (int?)null;
            ItemExtensions.StackLimit = _ => limit;
            var definition = definitions[input.Next(definitions.Length)];
            var item = new Item { Definition = definition, Level = (byte)input.Next(2), Durability = input.Next(8) };
            var other = new Item { Definition = input.Next(5) == 0 ? definitions[0] : definition, Level = (byte)input.Next(2), Durability = input.Next(8) };

            var size = Math.Min(255, Math.Max(1, limit ?? definition.Durability));
            var possible = definition.ItemSlot is null && size > 1 && ReferenceEquals(definition, other.Definition) && item.Level == other.Level;
            var freePieces = size - (int)other.Durability;

            Assert.That(item.CanCompletelyStackOn(other), Is.EqualTo(possible && freePieces >= (int)item.Durability));
            Assert.That(item.CanPartiallyStackOn(other), Is.EqualTo(possible && freePieces > 0));
            stacked += possible ? 1 : 0;
        }

        Assert.That(stacked, Is.GreaterThan(1000));
    }

    /// <summary>DM-021.</summary>
    /// <param name="slots">The slots of the definition.</param>
    /// <param name="level">The level of the item.</param>
    /// <param name="maximumLevel">The highest level of the definition.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(new[] { 0 }, 9, 15, true)]
    [TestCase(new[] { 7 }, 14, 15, true)]
    [TestCase(new[] { 7 }, 15, 15, false)]
    [TestCase(new[] { 8 }, 0, 15, false)]
    [TestCase(new[] { 9 }, 0, 13, false)]
    [TestCase(new[] { 10, 11 }, 0, 13, false)]
    [TestCase(new[] { 10, 1 }, 0, 13, true)]
    [TestCase(new int[0], 0, 13, false)]
    public void ArmsArmorAndWingsCanBeUpgraded(int[] slots, byte level, byte maximumLevel, bool expected)
    {
        var item = new Item { Level = level, Definition = new() { MaximumItemLevel = maximumLevel, ItemSlot = new TestSlotType(slots) } };
        Assert.That(item.CanLevelBeUpgraded(), Is.EqualTo(expected));
    }

    /// <summary>DM-022.</summary>
    /// <param name="durability">The exact durability.</param>
    /// <param name="expected">The durability which the client shows.</param>
    [TestCase(0.0, 0)]
    [TestCase(0.0001, 1)]
    [TestCase(0.9999, 1)]
    [TestCase(1.0, 1)]
    [TestCase(2.01, 3)]
    [TestCase(99.01, 100)]
    [TestCase(254.5, 255)]
    [TestCase(255.0, 255)]
    [TestCase(300.5, 255)]
    public void ClientShowsStartedPoints(double durability, int expected)
    {
        Assert.That(new Item { Durability = durability }.Durability(), Is.EqualTo(expected));
    }

    /// <summary>DM-023 and DM-024, also with a negative loss.</summary>
    /// <param name="durability">The durability before.</param>
    /// <param name="decrement">The lost durability.</param>
    /// <param name="remaining">The expected durability.</param>
    /// <param name="shown">The expected durability of the client.</param>
    /// <param name="changed">Whether the client sees a change.</param>
    [TestCase(10.0, 0.4, 9.6, 10, false)]
    [TestCase(9.6, 0.7, 8.9, 9, true)]
    [TestCase(2.5, 0.4, 2.1, 3, false)]
    [TestCase(0.5, 2.0, 0.0, 0, true)]
    [TestCase(0.0, 1.0, 0.0, 0, false)]
    [TestCase(254.5, -10.0, 264.5, 255, false)]
    [TestCase(1.0, -1.0, 2.0, 2, true)]
    public void WearIsOnlyReportedForWholePoints(double durability, double decrement, double remaining, int shown, bool changed)
    {
        var item = new Item { Durability = durability };

        Assert.That(item.DecreaseDurability(decrement), Is.EqualTo(changed));
        Assert.That(item.Durability, Is.EqualTo(remaining).Within(1e-9));
        Assert.That(item.Durability(), Is.EqualTo(shown));
    }

    /// <summary>Override stack limits are never lower than the item's own durability limit.</summary>
    /// <param name="ownDurability">The item definition durability.</param>
    /// <param name="overrideLimit">The requested stack limit override.</param>
    /// <param name="expected">The effective stack limit.</param>
    [TestCase(10, -5, 10)]
    [TestCase(10, 0, 10)]
    [TestCase(10, 3, 10)]
    [TestCase(10, 50, 50)]
    [TestCase(10, 300, 255)]
    [TestCase(1, 5, 5)]
    public void StackLimitOverrideNeverLowersOwnLimit(byte ownDurability, int overrideLimit, int expected)
    {
        var definition = new ItemDefinition { Group = 14, Number = 13, Durability = ownDurability };
        var item = new Item { Definition = definition, Durability = 1 };
        var other = new Item { Definition = definition, Durability = expected - 1 };

        Assert.That(item.MaximumStackSize(overrideLimit), Is.EqualTo(expected));
        Assert.That(item.IsStackable(overrideLimit), Is.EqualTo(expected > 1));
        Assert.That(item.CanCompletelyStackOn(other, overrideLimit), Is.True);
        Assert.That(item.CanPartiallyStackOn(other, overrideLimit), Is.True);

        other.Durability = expected;
        Assert.That(item.CanCompletelyStackOn(other, overrideLimit), Is.False);
        Assert.That(item.CanPartiallyStackOn(other, overrideLimit), Is.False);
    }

    /// <summary>Ticket parts that transform on a full stack keep their own limit.</summary>
    /// <param name="number">The item number in group 14.</param>
    [TestCase((short)29)]
    [TestCase((short)101)]
    [TestCase((short)110)]
    public void TransformingTicketPartsKeepOwnLimit(short number)
    {
        var definition = new ItemDefinition { Group = 14, Number = number, Durability = 5 };
        var item = new Item { Definition = definition, Durability = 2 };
        var other = new Item { Definition = definition, Durability = 3 };
        ItemExtensions.StackLimit = _ => 200;

        Assert.That(item.MaximumStackSize(200), Is.EqualTo(5));
        Assert.That(item.MaximumStackSize(), Is.EqualTo(5));
        Assert.That(item.IsStackable(200), Is.True);
        Assert.That(item.CanCompletelyStackOn(other, 200), Is.True);

        other.Durability = 4;
        Assert.That(item.CanCompletelyStackOn(other, 200), Is.False);
        Assert.That(item.CanPartiallyStackOn(other, 200), Is.True);

        other.Durability = 5;
        Assert.That(item.CanPartiallyStackOn(other, 200), Is.False);
    }

    /// <summary>An uncovered slot whose own limit is 1 but holds more than 1 piece uses its held count (capped at 255) and takes no more.</summary>
    /// <param name="held">The pieces already held in the slot.</param>
    /// <param name="expectedLimit">The expected effective stack limit.</param>
    [TestCase(2, 2)]
    [TestCase(5, 5)]
    [TestCase(255, 255)]
    [TestCase(300, 255)]
    public void UncoveredExistingStackKeepsHeldCountAndTakesNoMore(double held, int expectedLimit)
    {
        var definition = new ItemDefinition { Group = 14, Number = 13, Durability = 1 };
        var existing = new Item { Definition = definition, Durability = held };
        var single = new Item { Definition = definition, Durability = 1 };
        var multi = new Item { Definition = definition, Durability = 3 };

        var limit = existing.MaximumStackSize();
        Assert.That(limit, Is.EqualTo(expectedLimit));
        Assert.That(limit - Math.Min((int)existing.Durability, byte.MaxValue), Is.Zero);
        Assert.That(single.CanCompletelyStackOn(existing), Is.False);
        Assert.That(single.CanPartiallyStackOn(existing), Is.False);
        Assert.That(multi.CanCompletelyStackOn(existing), Is.False);
        Assert.That(multi.CanPartiallyStackOn(existing), Is.False);
    }

    /// <summary>Item 13/70 never stacks regardless of durability, override, or StackLimit delegate.</summary>
    [Test]
    public void Item13_70NeverStacks()
    {
        var definition = new ItemDefinition { Group = 13, Number = 70, Durability = 10 };
        var item = new Item { Definition = definition, Durability = 5 };
        var other = new Item { Definition = definition, Durability = 2 };
        ItemExtensions.StackLimit = _ => 200;

        Assert.Multiple(() =>
        {
            Assert.That(item.MaximumStackSize(), Is.EqualTo(1));
            Assert.That(item.MaximumStackSize(200), Is.EqualTo(1));
            Assert.That(item.IsStackable(), Is.False);
            Assert.That(item.IsStackable(200), Is.False);
            Assert.That(item.CanCompletelyStackOn(other), Is.False);
            Assert.That(item.CanCompletelyStackOn(other, 200), Is.False);
            Assert.That(item.CanPartiallyStackOn(other), Is.False);
            Assert.That(item.CanPartiallyStackOn(other, 200), Is.False);
        });
    }

    /// <summary>Time-limited items never stack, keep stack size 1, copy ExpiresAtUtc in AssignValues, and timed effects default IsPurchased to false.</summary>
    [Test]
    public void TimeLimitedItemsDoNotStackAndCopyExpiresAtUtc()
    {
        var endUtc = new DateTime(2027, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        var definition = new ItemDefinition { Group = 14, Number = 13, Durability = 10 };
        var timed = new Item { Definition = definition, Durability = 1, ExpiresAtUtc = endUtc };
        var permanent = new Item { Definition = definition, Durability = 1 };
        ItemExtensions.StackLimit = _ => 200;

        var copy = new Item();
        copy.AssignValues(timed);

        Assert.Multiple(() =>
        {
            Assert.That(timed.IsStackable(), Is.False);
            Assert.That(timed.IsStackable(200), Is.False);
            Assert.That(timed.MaximumStackSize(), Is.EqualTo(1));
            Assert.That(timed.MaximumStackSize(200), Is.EqualTo(1));
            Assert.That(timed.CanCompletelyStackOn(permanent), Is.False);
            Assert.That(permanent.CanCompletelyStackOn(timed), Is.False);
            Assert.That(timed.CanPartiallyStackOn(permanent), Is.False);
            Assert.That(permanent.CanPartiallyStackOn(timed), Is.False);
            Assert.That(timed.CanCompletelyStackOn(permanent, 200), Is.False);
            Assert.That(permanent.CanPartiallyStackOn(timed, 200), Is.False);
            Assert.That(copy.ExpiresAtUtc, Is.EqualTo(endUtc));
            Assert.That(new CharacterTimedEffect().IsPurchased, Is.False);
        });
    }

    [Test]
    public void AnyWearMatchesCountingInSmallSteps()
    {
        // 64 steps for each point can be calculated without rounding, so an integer model gives the exact result.
        const int stepsPerPoint = 64;
        var input = new Random(12);
        for (var i = 0; i < 500; i++)
        {
            var steps = input.Next(300 * stepsPerPoint);
            var item = new Item { Durability = (double)steps / stepsPerPoint };
            while (steps > 0)
            {
                var loss = input.Next(400);
                var before = ShownPoints(steps);
                steps = steps > loss ? steps - loss : 0;

                Assert.That(item.DecreaseDurability((double)loss / stepsPerPoint), Is.EqualTo(ShownPoints(steps) != before));
                Assert.That(item.Durability * stepsPerPoint, Is.EqualTo(steps));
            }
        }

        int ShownPoints(int steps) => Math.Min(255, (steps + stepsPerPoint - 1) / stepsPerPoint);
    }

    private class AlwaysEqualDefinition : ItemDefinition
    {
        public override bool Equals(object? obj) => obj is AlwaysEqualDefinition;

        public override int GetHashCode() => 0;
    }
}
