// <copyright file="Batch69CharacterSlotTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Threading;
using HNMO.GameLogic.PlayerActions.Character;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests Batch #69 Critical #3: startup character-slot repair applies moves and enforces uniqueness only with zero overflow.</summary>
[TestFixture]
internal sealed class Batch69CharacterSlotTests
{
    /// <summary>When all duplicates can be relocated, moves are executed and uniqueness is enforced.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExecuteStartupRepairAppliesMovesAndEnforcesUniqueWhenResolvedAsync()
    {
        var acc = Guid.NewGuid();
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var accounts = new Dictionary<Guid, IReadOnlyList<CharacterSlotRecord>>
        {
            [acc] =
            [
                new CharacterSlotRecord(Guid.NewGuid(), 0, t0),
                new CharacterSlotRecord(Guid.NewGuid(), 0, t0.AddMinutes(1)),
            ],
        };

        var applied = new List<(Guid AccountId, CharacterSlotMove Move)>();
        var uniqueCalled = false;

        var res = await RealmHost.ExecuteStartupCharacterSlotRepairAsync(
            accounts,
            maxSlots: 5,
            (accountId, move, _) =>
            {
                applied.Add((accountId, move));
                return Task.CompletedTask;
            },
            _ =>
            {
                uniqueCalled = true;
                return Task.CompletedTask;
            },
            NullLogger.Instance,
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res, Is.EqualTo((1, 1, 0, true)));
            Assert.That(applied, Has.Count.EqualTo(1));
            Assert.That(uniqueCalled, Is.True);
        });
    }

    /// <summary>When unresolved overflow remains, uniqueness enforcement is blocked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExecuteStartupRepairBlocksUniqueWhenOverflowRemainsAsync()
    {
        var acc = Guid.NewGuid();
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var accounts = new Dictionary<Guid, IReadOnlyList<CharacterSlotRecord>>
        {
            [acc] =
            [
                new CharacterSlotRecord(Guid.NewGuid(), 0, t0),
                new CharacterSlotRecord(Guid.NewGuid(), 1, t0.AddMinutes(1)),
                new CharacterSlotRecord(Guid.NewGuid(), 2, t0.AddMinutes(2)),
            ],
        };

        var uniqueCalled = false;
        var res = await RealmHost.ExecuteStartupCharacterSlotRepairAsync(
            accounts,
            maxSlots: 2,
            (_, _, _) => Task.CompletedTask,
            _ =>
            {
                uniqueCalled = true;
                return Task.CompletedTask;
            },
            NullLogger.Instance,
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res, Is.EqualTo((1, 0, 1, false)));
            Assert.That(uniqueCalled, Is.False);
        });
    }
}
