// <copyright file="Batch25SingleDbCoinDeltaTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>Verifies single-DB atomic delta-only account coin update logic, SQL guards, and tracker state safety.</summary>
[TestFixture]
internal sealed class Batch25SingleDbCoinDeltaTests
{
    /// <summary>Computes exact signed deltas (current - original) and detaches modified coin flags without disturbing other columns.</summary>
    [Test]
    public void CollectAndDetachComputesDeltasAndPreservesOtherModifiedColumns()
    {
        using var db = CreateOfflineAccountContext();
        var account = new Stored.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "delta_user",
            PasswordHash = "hash",
            WCoinC = 100,
            WCoinP = 50,
            GoblinPoints = 200,
            EMail = "old@example.invalid",
        };
        db.Attach(account);
        account.WCoinC = 140; // +40
        account.WCoinP = 20; // -30
        account.GoblinPoints = 200; // unchanged
        account.EMail = "new@example.invalid";

        var pending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);

        Assert.That(pending, Has.Count.EqualTo(1));
        var entry = pending[0];
        Assert.Multiple(() =>
        {
            Assert.That(entry.Delta.AccountId, Is.EqualTo(account.Id));
            Assert.That(entry.Delta.DeltaWCoinC, Is.EqualTo(40));
            Assert.That(entry.Delta.DeltaWCoinP, Is.EqualTo(-30));
            Assert.That(entry.Delta.DeltaGoblinPoints, Is.Zero);
            Assert.That(entry.Delta.IsZero, Is.False);

            var tracked = db.Entry(account);
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.False);
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinP)).IsModified, Is.False);
            Assert.That(tracked.Property(nameof(Stored.Account.GoblinPoints)).IsModified, Is.False);
            Assert.That(tracked.Property(nameof(Stored.Account.EMail)).IsModified, Is.True);
        });
    }

    /// <summary>Zero net coin delta emits no SQL update and clears IsModified so EF never writes a stale total.</summary>
    [Test]
    public void CollectAndDetachSkipsZeroDeltaUpdates()
    {
        using var db = CreateOfflineAccountContext();
        var account = new Stored.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "zero_user",
            PasswordHash = "hash",
            WCoinC = 100,
            WCoinP = 50,
            GoblinPoints = 25,
        };
        db.Attach(account);

        var wcProp = db.Entry(account).Property(nameof(Stored.Account.WCoinC));
        wcProp.CurrentValue = 120;
        wcProp.CurrentValue = 100;
        wcProp.IsModified = true;

        var pending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);
        Assert.Multiple(() =>
        {
            Assert.That(pending, Is.Empty);
            Assert.That(wcProp.IsModified, Is.False);
        });
    }

    /// <summary>Delta arithmetic rejects negative results, Int32 overflow, and out-of-range deltas.</summary>
    [Test]
    public void BoundsChecksGuardNegativeAndOverflow()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AccountCoinDeltaHelper.TryApplyDelta(100, -100, out var zero), Is.True);
            Assert.That(zero, Is.Zero);
            Assert.That(AccountCoinDeltaHelper.TryApplyDelta(100, -101, out var stayLow), Is.False);
            Assert.That(stayLow, Is.EqualTo(100));
            Assert.That(AccountCoinDeltaHelper.TryApplyDelta(int.MaxValue - 5, 5, out var max), Is.True);
            Assert.That(max, Is.EqualTo(int.MaxValue));
            Assert.That(AccountCoinDeltaHelper.TryApplyDelta(int.MaxValue - 5, 6, out var stayHigh), Is.False);
            Assert.That(stayHigh, Is.EqualTo(int.MaxValue - 5));
            Assert.Throws<OverflowException>(() => AccountCoinDeltaHelper.ComputeDelta(-10, int.MaxValue));
        });
    }

    /// <summary>SQL template applies atomic delta-only updates with bigint bounds guards, RETURNING, and no 2PC PREPARE.</summary>
    [Test]
    public void AtomicUpdateSqlUsesDeltaGuardsWithoutPreparedTransactions()
    {
        const string Sql = AccountCoinDeltaHelper.AtomicUpdateSql;
        Assert.Multiple(() =>
        {
            Assert.That(Sql, Does.Contain("UPDATE data.\"Account\""));
            Assert.That(Sql, Does.Contain("\"WCoinC\"::bigint + @dWCoinC"));
            Assert.That(Sql, Does.Contain("\"WCoinP\"::bigint + @dWCoinP"));
            Assert.That(Sql, Does.Contain("\"GoblinPoints\"::bigint + @dGoblinPoints"));
            Assert.That(Sql, Does.Contain("BETWEEN 0 AND 2147483647"));
            Assert.That(Sql, Does.Contain("RETURNING \"WCoinC\", \"WCoinP\", \"GoblinPoints\""));
            Assert.That(Sql, Does.Not.Contain("PREPARE TRANSACTION"));
        });
    }

    /// <summary>RestoreModifiedState restores pre-save values on failure and ApplyReturnedBalances refreshes tracked rows after commit.</summary>
    [Test]
    public void RestoreAndRefreshPreserveTrackedStateAccurately()
    {
        using var db = CreateOfflineAccountContext();
        var account = new Stored.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "state_user",
            PasswordHash = "hash",
            WCoinC = 100,
            WCoinP = 50,
            GoblinPoints = 10,
        };
        db.Attach(account);
        account.WCoinC = 125;

        var pending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);
        Assert.That(pending, Has.Count.EqualTo(1));

        // Failure/retry path restores OriginalValue, CurrentValue, and IsModified.
        AccountCoinDeltaHelper.RestoreModifiedState(pending);
        var tracked = db.Entry(account);
        Assert.Multiple(() =>
        {
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(100));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(125));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.True);
        });

        // Success path writes back authoritative DB balances (e.g. including a concurrent +500 admin grant).
        AccountCoinDeltaHelper.ApplyReturnedBalances([(pending[0], 625, 50, 10)]);
        Assert.Multiple(() =>
        {
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(625));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(625));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.False);
        });
    }

    private static AccountContext CreateOfflineAccountContext()
    {
        var options = new DbContextOptionsBuilder<AccountContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options;
        return new AccountContext(options);
    }
}
