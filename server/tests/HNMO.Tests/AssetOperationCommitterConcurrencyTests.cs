// <copyright file="AssetOperationCommitterConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Deterministic concurrency and failure tests for <see cref="AssetOperationCommitter"/> and
/// <see cref="Player.DisconnectWithoutSave"/> (R1 audit of PR #575).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AssetOperationCommitterConcurrencyTests
{
    [TearDown]
    public void TearDown()
    {
        AssetOperationCommitter.BeforeClearUncertainRemoveForTests = null;
        AssetOperationCommitter.BeforeExpiredRemoveForTests = null;
        AssetOperationCommitter.UtcNow = static () => DateTime.UtcNow;
    }

    /// <summary>
    /// T01: An older <see cref="AssetOperationCommitter.ClearUncertain"/> that already observed its entry must not
    /// remove a newer operation that replaced it before <c>TryRemove</c> executes.
    /// </summary>
    [Test]
    public void ClearUncertain_DoesNotRemoveNewerOperation_WhenInterleaved()
    {
        var accountId = Guid.NewGuid();
        var opA = Guid.NewGuid();
        var opB = Guid.NewGuid();
        var now = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        AssetOperationCommitter.UtcNow = () => now;
        AssetOperationCommitter.SetUncertainForTests(accountId, opA, now);

        try
        {
            AssetOperationCommitter.BeforeClearUncertainRemoveForTests = () =>
            {
                AssetOperationCommitter.BeforeClearUncertainRemoveForTests = null;
                AssetOperationCommitter.SetUncertainForTests(accountId, opB, now.AddSeconds(1));
            };

            AssetOperationCommitter.ClearUncertain(accountId, opA);

            Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.True, "Operation B must remain uncertain after stale ClearUncertain(A).");
        }
        finally
        {
            AssetOperationCommitter.ClearUncertain(accountId, opB);
        }
    }

    /// <summary>
    /// T01 (ABA): Even when the same <see cref="Guid"/> operation ID is re-entered at the exact same timestamp,
    /// generation tracking prevents a stale <see cref="AssetOperationCommitter.ClearUncertain"/> from removing the newer entry.
    /// </summary>
    [Test]
    public void ClearUncertain_DoesNotRemoveRepeatedOperationId_ABA()
    {
        var accountId = Guid.NewGuid();
        var opA = Guid.NewGuid();
        var now = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        AssetOperationCommitter.UtcNow = () => now;
        AssetOperationCommitter.SetUncertainForTests(accountId, opA, now);

        try
        {
            AssetOperationCommitter.BeforeClearUncertainRemoveForTests = () =>
            {
                AssetOperationCommitter.BeforeClearUncertainRemoveForTests = null;
                AssetOperationCommitter.SetUncertainForTests(accountId, opA, now);
            };

            AssetOperationCommitter.ClearUncertain(accountId, opA);

            Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.True, "Newer generation of the same operation ID must remain uncertain.");
        }
        finally
        {
            AssetOperationCommitter.ClearUncertain(accountId, opA);
        }
    }

    /// <summary>
    /// T02: When an expired entry is replaced by a fresh operation before <see cref="AssetOperationCommitter.IsUncertain"/>
    /// removes the expired entry, <see cref="AssetOperationCommitter.IsUncertain"/> must re-read and return <c>true</c>.
    /// </summary>
    [Test]
    public void IsUncertain_DoesNotReturnFalse_WhenExpiredEntryIsReplacedBeforeRemoval()
    {
        var accountId = Guid.NewGuid();
        var opA = Guid.NewGuid();
        var opB = Guid.NewGuid();
        var now = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        AssetOperationCommitter.UtcNow = () => now;
        AssetOperationCommitter.SetUncertainForTests(accountId, opA, now - AssetOperationCommitter.UncertainLimit - TimeSpan.FromSeconds(1));

        try
        {
            AssetOperationCommitter.BeforeExpiredRemoveForTests = () =>
            {
                AssetOperationCommitter.BeforeExpiredRemoveForTests = null;
                AssetOperationCommitter.SetUncertainForTests(accountId, opB, now);
            };

            var uncertain = AssetOperationCommitter.IsUncertain(accountId, NullLogger.Instance);

            Assert.That(uncertain, Is.True, "IsUncertain must not return false while Operation B is uncertain.");
            Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.True);
        }
        finally
        {
            AssetOperationCommitter.ClearUncertain(accountId, opB);
        }
    }

    /// <summary>
    /// T03: When <see cref="Player.DisconnectAsync"/> throws during <see cref="Player.DisconnectWithoutSave"/>,
    /// <see cref="AssetOperationCommitter"/> must keep the account marked uncertain (not clear it in <c>finally</c>).
    /// </summary>
    [Test]
    public async Task DisconnectWithoutSave_DoesNotClearUncertain_WhenDisconnectThrowsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.PlayerState.StateChanged += _ => throw new InvalidOperationException("Simulated disconnect failure.");
        var accountId = Guid.NewGuid();
        var opId = Guid.NewGuid();
        var request = new AssetOperationRequest(opId, accountId, "escrow-claim", "hash", "escrow", "test", []);

        try
        {
            AssetOperationCommitter.MarkOutcomeLost(player, request);
            Assert.That(player.SavesDisabled, Is.True);
            await player.DisconnectWithoutSaveTask!.ConfigureAwait(false);

            Assert.That(AssetOperationCommitter.IsUncertain(accountId), Is.True, "Failed disconnect must not clear uncertain state.");
        }
        finally
        {
            AssetOperationCommitter.ClearUncertain(accountId, opId);
        }
    }
}
