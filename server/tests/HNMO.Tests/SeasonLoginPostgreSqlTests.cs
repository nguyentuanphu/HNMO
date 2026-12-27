// <copyright file="SeasonLoginPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// PostgreSQL integration tests for <c>data."HnmoSeasonLogin"</c> across all four seasons
/// (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>): concurrent claims, crash/expiry via database <c>now()</c>,
/// late sign-out, and sign-out before a late background write. Runs when <c>HNMO_TEST_POSTGRES</c> is set.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class SeasonLoginPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private static readonly string[] AllSeasons =
    [
        HnmoSeasonInstance.SeasonSix,
        HnmoSeasonInstance.SeasonNine,
        HnmoSeasonInstance.Arena,
        HnmoSeasonInstance.Classic,
    ];

    /// <summary>Ensures <see cref="PostgresBootstrap.EnsureSharedSchemaAsync"/> creates <c>data."HnmoSeasonLogin"</c>.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BootstrapEnsureSharedSchema_CreatesHnmoSeasonLoginTableAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(this.DatabaseConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""SELECT to_regclass('data."HnmoSeasonLogin"') IS NOT NULL""", conn);
        var exists = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        Assert.That(exists, Is.True);
    }

    /// <summary>
    /// Across all 4 seasons: when multi-season is allowed, both seasons record rows; when not allowed,
    /// concurrent claims from two programs serialize via advisory lock and only one succeeds.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task TwoProgramsAtOnce_AllFourSeasons_AllowedAndNotAllowedAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);

        for (var i = 0; i < AllSeasons.Length; i++)
        {
            var firstSeason = AllSeasons[i];
            var secondSeason = AllSeasons[(i + 1) % AllSeasons.Length];
            var login = $"pg_dual_{i}";
            var sharedA = new PostgresArenaShared(this.DatabaseConnection);
            var sharedB = new PostgresArenaShared(this.DatabaseConnection);

            // 1. Allowed: both seasons can hold rows simultaneously under composite PK ("Login", "Season").
            sharedA.RecordSeasonLogin(login, firstSeason, "holder-a", TimeSpan.FromMinutes(2));
            sharedB.RecordSeasonLogin(login, secondSeason, "holder-b", TimeSpan.FromMinutes(2));
            var rowsAllowed = await this.CountRowsAsync(login).ConfigureAwait(false);
            Assert.That(rowsAllowed, Is.EqualTo(2), $"{firstSeason}+{secondSeason} allowed must keep both rows.");

            sharedA.ReleaseSeasonLogin(login, firstSeason, "holder-a");
            sharedB.ReleaseSeasonLogin(login, secondSeason, "holder-b");
            Assert.That(await this.CountRowsAsync(login).ConfigureAwait(false), Is.Zero);

            // 2. Not allowed: two programs racing at the same moment -> exactly one Claimed, one HeldByOtherSeason.
            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var t1 = Task.Run(async () =>
            {
                await barrier.Task.ConfigureAwait(false);
                return sharedA.TryClaimSeasonLogin(login, firstSeason, "holder-a", TimeSpan.FromMinutes(2));
            });
            var t2 = Task.Run(async () =>
            {
                await barrier.Task.ConfigureAwait(false);
                return sharedB.TryClaimSeasonLogin(login, secondSeason, "holder-b", TimeSpan.FromMinutes(2));
            });
            barrier.SetResult();
            var results = await Task.WhenAll(t1, t2).ConfigureAwait(false);

            Assert.That(results.Count(r => r == SeasonLoginClaimResult.Claimed), Is.EqualTo(1));
            Assert.That(results.Count(r => r == SeasonLoginClaimResult.HeldByOtherSeason), Is.EqualTo(1));

            // Clean up whichever won.
            sharedA.ReleaseSeasonLogin(login, firstSeason, "holder-a");
            sharedB.ReleaseSeasonLogin(login, secondSeason, "holder-b");
        }
    }

    /// <summary>
    /// Crashed program rows expire by database <c>now()</c>, allowing another season to claim;
    /// live rows renewed by heartbeat stay protected; late sign-out from an old holder does not evict a newer session.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task CrashExpiryAndLateSignOut_BehaveCorrectlyOnPostgresAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var shared = new PostgresArenaShared(this.DatabaseConnection);
        const string login = "pg_crash_user";

        Assert.That(
            shared.TryClaimSeasonLogin(login, HnmoSeasonInstance.SeasonSix, "old-holder", TimeSpan.FromMinutes(2)),
            Is.EqualTo(SeasonLoginClaimResult.Claimed));

        // Simulate crash: expire the row in PostgreSQL using database now().
        await using (var conn = new NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var expireCmd = new NpgsqlCommand(
                """UPDATE data."HnmoSeasonLogin" SET "ExpiresAtUtc" = now() - interval '5 seconds' WHERE "Login" = @login""",
                conn);
            expireCmd.Parameters.AddWithValue("login", login);
            await expireCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        // Second season can now atomically claim the account.
        Assert.That(
            shared.TryClaimSeasonLogin(login, HnmoSeasonInstance.Classic, "new-holder", TimeSpan.FromMinutes(2)),
            Is.EqualTo(SeasonLoginClaimResult.Claimed));

        // Late sign-out from the old holder (or even same season with old holder) must not delete the newer holder's row.
        shared.ReleaseSeasonLogin(login, HnmoSeasonInstance.SeasonSix, "old-holder");
        shared.ReleaseSeasonLogin(login, HnmoSeasonInstance.Classic, "stale-holder");
        Assert.That(
            shared.TryClaimSeasonLogin(login, HnmoSeasonInstance.SeasonNine, "s9-holder", TimeSpan.FromMinutes(2)),
            Is.EqualTo(SeasonLoginClaimResult.HeldByOtherSeason));

        shared.ReleaseSeasonLogin(login, HnmoSeasonInstance.Classic, "new-holder");
    }

    /// <summary>
    /// Tests the exact race where sign-out runs before a late background write lands:
    /// the next heartbeat sends only currently signed-in logins and deletes the stale row so the player is not locked out.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task SignOutBeforeLateWrite_HeartbeatDeletesStaleRowAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var shared = new PostgresArenaShared(this.DatabaseConnection);
        const string login = "pg_late_write";
        const string holder = "s6-live-holder";

        // Player signs out first (nothing in DB yet), then a delayed background RecordSeasonLogin lands.
        shared.ReleaseSeasonLogin(login, HnmoSeasonInstance.SeasonSix, holder);
        shared.RecordSeasonLogin(login, HnmoSeasonInstance.SeasonSix, holder, TimeSpan.FromMinutes(2));
        Assert.That(await this.CountRowsAsync(login).ConfigureAwait(false), Is.EqualTo(1));

        // Heartbeat runs with the real signed-in list (which does NOT contain 'pg_late_write').
        shared.RenewSeasonLogins(HnmoSeasonInstance.SeasonSix, holder, ["other_signed_in_user"], TimeSpan.FromMinutes(2));
        Assert.That(await this.CountRowsAsync(login).ConfigureAwait(false), Is.Zero);

        // Another season can now claim with "not allowed" enabled.
        Assert.That(
            shared.TryClaimSeasonLogin(login, HnmoSeasonInstance.Arena, "arena-holder", TimeSpan.FromMinutes(2)),
            Is.EqualTo(SeasonLoginClaimResult.Claimed));
        shared.ReleaseSeasonLogin(login, HnmoSeasonInstance.Arena, "arena-holder");
    }

    /// <summary>
    /// Verifies <see cref="PostgresArenaShared.RenewSeasonLogins"/> inserts missing rows for active logins
    /// (for example when the initial write failed or was pruned before renewal).
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task RenewSeasonLogins_InsertsMissingRowForActiveLoginAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var shared = new PostgresArenaShared(this.DatabaseConnection);
        const string login = "pg_renew_insert";
        const string holder = "s6-renew-holder";

        // No row exists yet; heartbeat renewal must insert it so the active player stays protected.
        shared.RenewSeasonLogins(HnmoSeasonInstance.SeasonSix, holder, [login], TimeSpan.FromMinutes(2));
        Assert.That(await this.CountRowsAsync(login).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(
            shared.TryClaimSeasonLogin(login, HnmoSeasonInstance.Classic, "classic-holder", TimeSpan.FromMinutes(2)),
            Is.EqualTo(SeasonLoginClaimResult.HeldByOtherSeason));

        shared.ReleaseSeasonLogin(login, HnmoSeasonInstance.SeasonSix, holder);
    }

    private async Task<long> CountRowsAsync(string login)
    {
        await using var conn = new NpgsqlConnection(this.DatabaseConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """SELECT count(*) FROM data."HnmoSeasonLogin" WHERE "Login" = @login""",
            conn);
        cmd.Parameters.AddWithValue("login", login.Trim().ToLowerInvariant());
        return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }
}
