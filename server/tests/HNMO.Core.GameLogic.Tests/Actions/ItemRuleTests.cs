// <copyright file="ItemRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.Limits;
using HNMO.Pathfinding;

/// <summary>Tests the rules for moving and picking up items.</summary>
[TestFixture]
internal class ItemRuleTests
{
    /// <summary>A stack goes into another one completely, or fills it up (ITEM-MOVE-STACK-001).</summary>
    /// <param name="source">The size of the moved stack.</param>
    /// <param name="target">The size of the other stack.</param>
    /// <param name="maximum">The largest size.</param>
    /// <param name="kind">The expected kind.</param>
    /// <param name="sourceAfter">The expected rest of the moved stack.</param>
    /// <param name="targetAfter">The expected size of the other stack.</param>
    [TestCase(20, 240, 255, StackKind.Partial, 5, 255)]
    [TestCase(15, 240, 255, StackKind.Full, 0, 255)]
    [TestCase(16, 240, 255, StackKind.Partial, 1, 255)]
    [TestCase(3, 4, 255, StackKind.Full, 0, 7)]
    [TestCase(300, 5, 255, StackKind.Partial, 50, 255)]
    [TestCase(20, 255, 255, StackKind.None, 20, 255)]
    [TestCase(1, 0, 1, StackKind.None, 1, 0)]
    public void Stacks(int source, int target, int maximum, StackKind kind, int sourceAfter, int targetAfter)
        => Assert.That(ItemStacking.Merge(source, target, maximum, false), Is.EqualTo(new StackResult(kind, sourceAfter, targetAfter)));

    /// <summary>During a trade or a mix no stack disappears. Unconfirmed: if it would fit completely, nothing changes.</summary>
    [Test]
    public void StacksWithAnOpenBackup()
    {
        Assert.That(ItemStacking.Merge(3, 4, 255, true), Is.EqualTo(new StackResult(StackKind.None, 3, 4)));
        Assert.That(ItemStacking.Merge(20, 240, 255, true), Is.EqualTo(new StackResult(StackKind.Partial, 5, 255)));
    }

    /// <summary>No piece is lost or added, and no stack becomes too large.</summary>
    [Test]
    public void StackingKeepsTheNumberOfPieces()
    {
        var random = new Random(4711);
        for (var i = 0; i < 20_000; i++)
        {
            var maximum = random.Next(1, 256);
            var (source, target) = (random.Next(1, maximum + 1), random.Next(1, maximum + 1));
            var result = ItemStacking.Merge(source, target, maximum, random.Next(2) == 0);

            Assert.That(result.Source + result.Target, Is.EqualTo(source + target));
            Assert.That(result.Source, Is.InRange(0, source));
            Assert.That(result.Target, Is.InRange(target, maximum));
            Assert.That(result.Kind == StackKind.Full, Is.EqualTo(result.Source == 0));
        }
    }

    /// <summary>The distance is cut to a whole number, so 3.99 is still in reach (ITEM-PICKUP-001).</summary>
    /// <param name="x">The x-coordinate of the drop.</param>
    /// <param name="y">The y-coordinate of the drop.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(100, 100, true)]
    [TestCase(103, 100, true)]
    [TestCase(104, 100, false)]
    [TestCase(96, 100, false)]
    [TestCase(97, 98, true)]
    [TestCase(103, 102, true)]
    [TestCase(103, 103, false)]
    public void PickupReach(byte x, byte y, bool expected)
        => Assert.That(PickupRules.IsInReach(new Point(100, 100), new Point(x, y)), Is.EqualTo(expected));

    /// <summary>The money with the pile of Zen can reach the limit, but not exceed it.</summary>
    /// <param name="money">The money of the player.</param>
    /// <param name="amount">The money on the ground.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(1_999_999_000, 1000u, true)]
    [TestCase(1_999_999_000, 1001u, false)]
    [TestCase(2_000_000_000, uint.MaxValue, false)]
    public void PickupOfMoney(int money, uint amount, bool expected)
        => Assert.That(PickupRules.FitsMoney(money, amount, 2_000_000_000), Is.EqualTo(expected));

    /// <summary>Without the extension the vault ends after slot 119, and an item must not reach over the last row (VAULT-EXTENDED-001, VAULT-HEIGHT-GUARD-001).</summary>
    /// <param name="isExtended">If set to <c>true</c>, the vault is extended.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="size">The width and height of the item.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(false, 119, 1, true)]
    [TestCase(false, 120, 1, false)]
    [TestCase(true, 120, 1, true)]
    [TestCase(true, 240, 1, false)]
    [TestCase(false, 104, 2, true)]
    [TestCase(false, 112, 2, false)]
    [TestCase(true, 112, 2, true)]
    public void PlacesInTheVault(bool isExtended, int slot, int size, bool expected)
        => Assert.That(new GridStorage<Box>(isExtended ? StorageLayout.ExtendedVault : StorageLayout.Vault).Fits(slot, new Box(size, size)), Is.EqualTo(expected));

    /// <summary>A two-handed weapon can't be worn together with a shield (ITEM-MOVE-001).</summary>
    [Test]
    public void TwoHandedWeaponAndShield()
        => Assert.That(HandSlotRules.Conflicts(EquipmentSlots.LeftHandSlot, new HandItem(2, false, true), new HandItem(2, true, false)), Is.True);

    private sealed record Box(int Width, int Height) : IGridItem;

    private sealed record HandItem(int Width, bool IsShield, bool FitsEitherHand) : IHandItem
    {
        public bool HasWearableSlots => true;

        public bool IsAmmunition => false;
    }
}
