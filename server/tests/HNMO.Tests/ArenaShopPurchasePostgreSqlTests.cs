// <copyright file="ArenaShopPurchasePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Real PostgreSQL tests for <c>data."HnmoArenaPurchase"</c> and the transactional open-purchase journal on
/// <see cref="PostgresArenaShared"/>. Runs when <c>HNMO_TEST_POSTGRES</c> is set.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class ArenaShopPurchasePostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>Ensures <see cref="PostgresBootstrap.EnsureSharedSchemaAsync"/> creates <c>data."HnmoArenaPurchase"</c>.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BootstrapEnsureSharedSchema_CreatesHnmoArenaPurchaseTableAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(this.DatabaseConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""SELECT to_regclass('data."HnmoArenaPurchase"') IS NOT NULL""", conn);
        Assert.That(await cmd.ExecuteScalarAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>Verifies buying deducts points, records the open row, and completing removes it while keeping points spent.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BuyAndComplete_RemovesPendingRowAndKeepsPointsSpentAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var shared = new PostgresArenaShared(this.DatabaseConnection);
        var login = "arena_buy_" + Guid.NewGuid().ToString("N")[..8];
        var characterId = Guid.NewGuid();
        var reference = $"{characterId:N}:{Guid.NewGuid():N}";

        Assert.That(shared.AddPoints(login, 80, 0, "2027-01-02"), Is.EqualTo(80));
        Assert.That(shared.TryBeginPurchase(reference, login, characterId, 50), Is.True);

        Assert.That(shared.GetPoints(login), Is.EqualTo(30));
        var pending = shared.PendingPurchases(login, characterId);
        Assert.That(pending, Has.Count.EqualTo(1));
        Assert.That(pending[0].Reference, Is.EqualTo(reference));
        Assert.That(pending[0].Points, Is.EqualTo(50));

        shared.CompletePurchase(reference);

        Assert.That(shared.GetPoints(login), Is.EqualTo(30));
        Assert.That(shared.PendingPurchases(login, characterId), Is.Empty);
    }

    /// <summary>Verifies cancelling the same open purchase twice refunds points exactly once.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task CancelTwice_RefundsPointsExactlyOnceAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var shared = new PostgresArenaShared(this.DatabaseConnection);
        var login = "arena_cancel_" + Guid.NewGuid().ToString("N")[..8];
        var characterId = Guid.NewGuid();
        var reference = $"{characterId:N}:{Guid.NewGuid():N}";

        Assert.That(shared.AddPoints(login, 80, 0, "2027-01-02"), Is.EqualTo(80));
        Assert.That(shared.TryBeginPurchase(reference, login, characterId, 50), Is.True);
        Assert.That(shared.GetPoints(login), Is.EqualTo(30));

        shared.CancelPurchase(reference, login, 50);
        shared.CancelPurchase(reference, login, 50);

        Assert.That(shared.GetPoints(login), Is.EqualTo(80));
        Assert.That(shared.PendingPurchases(login, characterId), Is.Empty);
    }

    /// <summary>Verifies two concurrent purchases for more than the balance allow only one to succeed.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task TwoConcurrentPurchases_OnlyOneSucceedsAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var sharedA = new PostgresArenaShared(this.DatabaseConnection);
        var sharedB = new PostgresArenaShared(this.DatabaseConnection);
        var login = "arena_race_" + Guid.NewGuid().ToString("N")[..8];
        var characterId = Guid.NewGuid();
        var refA = $"{characterId:N}:a:{Guid.NewGuid():N}";
        var refB = $"{characterId:N}:b:{Guid.NewGuid():N}";

        Assert.That(sharedA.AddPoints(login, 80, 0, "2027-01-02"), Is.EqualTo(80));

        var taskA = Task.Run(() => sharedA.TryBeginPurchase(refA, login, characterId, 50));
        var taskB = Task.Run(() => sharedB.TryBeginPurchase(refB, login, characterId, 50));
        var results = await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

        Assert.That(results.Count(r => r), Is.EqualTo(1));
        Assert.That(sharedA.GetPoints(login), Is.EqualTo(30));
        Assert.That(sharedA.PendingPurchases(login, characterId), Has.Count.EqualTo(1));
    }
}
