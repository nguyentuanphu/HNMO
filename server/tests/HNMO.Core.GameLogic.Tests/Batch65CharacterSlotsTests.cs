// <copyright file="Batch65CharacterSlotsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.PlayerActions.Character;

/// <summary>Tests for Topic 7 of Batch #65: character slot uniqueness, repair, locking, and admin edit rules.</summary>
[TestFixture]
internal sealed class Batch65CharacterSlotsTests
{
    /// <summary>Startup repair keeps the earliest character in place, moves duplicates to lowest free slots, and flags overflow without deleting anyone.</summary>
    [Test]
    public void RepairKeepsEarliestMovesDuplicatesAndSkipsConstraintOnOverflow()
    {
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var id1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var id2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var id3 = Guid.Parse("00000000-0000-0000-0000-000000000003");

        var plan = CharacterSlotRepair.PlanRepair(
            [
                new CharacterSlotRecord(id2, 0, t0.AddMinutes(5)),
                new CharacterSlotRecord(id1, 0, t0),
                new CharacterSlotRecord(id3, 0, t0.AddMinutes(10)),
            ],
            maximumCharactersPerAccount: 3);

        Assert.Multiple(() =>
        {
            Assert.That(plan.CanCreateUniqueConstraint, Is.True);
            Assert.That(plan.Unresolved, Is.Empty);
            Assert.That(plan.Moves.Select(m => (m.CharacterId, m.NewSlot)), Is.EqualTo(new[] { (id2, (byte)1), (id3, (byte)2) }));
        });

        var overflow = CharacterSlotRepair.PlanRepair(
            [
                new CharacterSlotRecord(id1, 0, t0),
                new CharacterSlotRecord(id2, 0, t0.AddMinutes(5)),
            ],
            maximumCharactersPerAccount: 1);

        Assert.Multiple(() =>
        {
            Assert.That(overflow.CanCreateUniqueConstraint, Is.False);
            Assert.That(overflow.Moves, Is.Empty);
            Assert.That(overflow.Unresolved.Select(u => u.CharacterId), Is.EqualTo(new[] { id2 }));
        });
    }

    /// <summary>Per-account slot lock serializes access and prunes its entry once released.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountSlotLockSerializesAndReleasesEntryAsync()
    {
        var lease = await AccountSlotLock.AcquireAsync("acct-lock").ConfigureAwait(false);
        Assert.That(AccountSlotLock.ActiveLockCount, Is.EqualTo(1));
        lease.Dispose();
        Assert.That(AccountSlotLock.ActiveLockCount, Is.Zero);
    }

    /// <summary>Admin edit rules lock class once initialized, reject A↔B swaps in one save, and allow moving A into B's old slot when B is deleted.</summary>
    [Test]
    public void AdminRulesLockClassRejectSwapAndAllowDeleteThenMove()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var original = new Dictionary<Guid, byte> { [a] = 0, [b] = 1 };

        var swap = CharacterSlotAdminRules.ValidateSlotEdit(original, new Dictionary<Guid, byte> { [a] = 1, [b] = 0 });
        var deleteAndMove = CharacterSlotAdminRules.ValidateSlotEdit(original, new Dictionary<Guid, byte> { [a] = 1 }, new HashSet<Guid> { b });

        Assert.Multiple(() =>
        {
            Assert.That(CharacterSlotAdminRules.IsClassLocked(isInitialized: true), Is.True);
            Assert.That(CharacterSlotAdminRules.IsClassLocked(isInitialized: false), Is.False);
            Assert.That((swap.IsAllowed, swap.ErrorCode), Is.EqualTo((false, "swapRejected")));
            Assert.That(deleteAndMove.IsAllowed, Is.True);
        });
    }
}
