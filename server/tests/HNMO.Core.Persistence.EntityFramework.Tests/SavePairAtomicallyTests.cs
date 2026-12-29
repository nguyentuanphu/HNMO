// <copyright file="SavePairAtomicallyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Data;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>Tests partner connection lifecycle during <see cref="EntityFrameworkContextBase.SavePairAtomicallyAsync"/>.</summary>
[TestFixture]
internal sealed class SavePairAtomicallyTests
{
    private const string OfflineConnA = "Host=localhost;Database=offline_a;Username=u;Password=secret_a";
    private const string OfflineConnB = "Host=localhost;Database=offline_b;Username=u;Password=secret_b";

    /// <summary>Offline test confirming swapping and restoring a partner context leaves both connections undisposed with original connection string preserved.</summary>
    [Test]
    public void SwapAndRestoreLeavesBothConnectionsUndisposedAndPreservesPassword()
    {
        using var primary = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(OfflineConnA).Options);
        using var partner = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(OfflineConnB).Options);

        var sharedConnection = primary.Database.GetDbConnection();
        var originalPartnerConnection = partner.Database.GetDbConnection();
        var originalPartnerConnectionString = partner.Database.GetConnectionString();

        EntityFrameworkContextBase.AttachSharedConnection(partner.Database, sharedConnection);
        Assert.That(partner.Database.GetDbConnection(), Is.SameAs(sharedConnection));

        EntityFrameworkContextBase.RestorePartnerConnection(partner.Database, originalPartnerConnectionString);

        // Shared connection on primary must not be disposed.
        Assert.DoesNotThrow(() => _ = sharedConnection.ConnectionString);
        Assert.That(sharedConnection.State, Is.EqualTo(ConnectionState.Closed));

        // Partner gets a fresh undisposed connection (not the disposed original, not the shared connection) with password intact.
        var restoredPartnerConnection = partner.Database.GetDbConnection();
        Assert.That(restoredPartnerConnection, Is.Not.SameAs(sharedConnection));
        Assert.That(restoredPartnerConnection, Is.Not.SameAs(originalPartnerConnection));
        Assert.That(restoredPartnerConnection.State, Is.EqualTo(ConnectionState.Closed));
        Assert.That(partner.Database.GetConnectionString(), Is.EqualTo(OfflineConnB));
        Assert.DoesNotThrow(() => _ = restoredPartnerConnection.ConnectionString);

        // Second swap in reverse direction (partner -> primary) also leaves both usable.
        var primaryConnectionString = primary.Database.GetConnectionString();
        EntityFrameworkContextBase.AttachSharedConnection(primary.Database, restoredPartnerConnection);
        EntityFrameworkContextBase.RestorePartnerConnection(primary.Database, primaryConnectionString);

        var restoredPrimaryConnection = primary.Database.GetDbConnection();
        Assert.That(restoredPrimaryConnection, Is.Not.SameAs(restoredPartnerConnection));
        Assert.That(restoredPrimaryConnection.State, Is.EqualTo(ConnectionState.Closed));
        Assert.That(primary.Database.GetConnectionString(), Is.EqualTo(OfflineConnA));
    }

    /// <summary>Real PostgreSQL integration test: trade A→B, save both A and B afterwards, then trade B→A with zero ObjectDisposedException.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavePairAtomicallySupportsSubsequentSavesAndReverseTradeOnPostgresAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));

        Guid idA;
        Guid idB;
        using (var seed = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, Microsoft.Extensions.Logging.Abstractions.NullLogger<EntityFrameworkContext>.Instance))
        {
            var a = seed.CreateNew<Account>();
            a.LoginName = "paira";
            a.WCoinC = 100;
            var b = seed.CreateNew<Account>();
            b.LoginName = "pairb";
            b.WCoinC = 50;
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
            idA = a.Id;
            idB = b.Id;
        }

        using var ctxA = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, Microsoft.Extensions.Logging.Abstractions.NullLogger<EntityFrameworkContext>.Instance);
        using var ctxB = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, Microsoft.Extensions.Logging.Abstractions.NullLogger<EntityFrameworkContext>.Instance);
        var accA = (await ctxA.GetByIdAsync<Account>(idA).ConfigureAwait(false))!;
        var accB = (await ctxB.GetByIdAsync<Account>(idB).ConfigureAwait(false))!;

        // Trade 1: A -> B
        accA.WCoinC -= 10;
        accB.WCoinC += 10;
        Assert.That(await ctxA.SavePairAtomicallyAsync(ctxB).ConfigureAwait(false), Is.True);

        // Subsequent individual saves on BOTH contexts must succeed with zero ObjectDisposedException.
        accA.WCoinC += 5;
        accB.WCoinC += 7;
        Assert.That(await ctxA.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(await ctxB.SaveChangesAsync().ConfigureAwait(false), Is.True);

        // Trade 2 in reverse direction: B -> A
        accB.WCoinC -= 3;
        accA.WCoinC += 3;
        Assert.That(await ctxB.SavePairAtomicallyAsync(ctxA).ConfigureAwait(false), Is.True);

        using var verify = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, Microsoft.Extensions.Logging.Abstractions.NullLogger<EntityFrameworkContext>.Instance);
        var finalA = (await verify.GetByIdAsync<Account>(idA).ConfigureAwait(false))!;
        var finalB = (await verify.GetByIdAsync<Account>(idB).ConfigureAwait(false))!;
        Assert.That(finalA.WCoinC, Is.EqualTo(98));
        Assert.That(finalB.WCoinC, Is.EqualTo(64));
    }
}
