// <copyright file="WebLoginTicketInvariantTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.GameLogic.PlayerActions;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Invariants of the website's login ticket at the store (the part of the reconnect that the browser cannot see):
/// expiry, single use, account binding, and what a refused redeem does to the ticket. The PostgreSQL cases run only
/// against a test server named by <c>HNMO_TEST_POSTGRES</c> or <c>HNMO_E2E_PG_ADMIN</c> (a connection string of the isolated
/// reconnect stack); they use a database of their own and are ignored without it.
/// </summary>
[TestFixture]
public class WebLoginTicketInvariantTests
{
    private const string Account = "test300";

    /// <summary>A redeem for another account is refused AND uses the ticket up (contract finding, see the audit report).</summary>
    [Test]
    public async Task WrongAccountRefusesAndConsumesTheTicketAsync()
    {
        var clock = new Clock();
        var memory = new WebLoginTicketStore(clock);
        var (first, _) = memory.Issue(Account);
        Assert.That(memory.TryRedeem("test400", first), Is.False, "another account is refused");
        Assert.That(memory.TryRedeem(Account, first), Is.False, "memory store: the refused redeem consumed the ticket");

        var shared = new Shared(clock);
        var store = new WebLoginTicketStore(clock);
        var (second, _) = await store.IssueAsync(Account, shared).ConfigureAwait(false);
        Assert.That(await store.TryRedeemAsync("test400", second, shared).ConfigureAwait(false), Is.False);
        Assert.That(await store.TryRedeemAsync(Account, second, shared).ConfigureAwait(false), Is.False, "shared store: the refused redeem consumed the ticket");
    }

    /// <summary>Expired (60 s) and second redeems are refused, with the shared store deciding.</summary>
    [Test]
    public async Task ExpiredAndSecondRedeemAreRefusedAsync()
    {
        var clock = new Clock();
        var shared = new Shared(clock);
        var store = new WebLoginTicketStore(clock);
        Assert.That(WebLoginTicketStore.TicketLifetime, Is.EqualTo(TimeSpan.FromSeconds(60)));
        var (fresh, expires) = await store.IssueAsync(Account, shared).ConfigureAwait(false);
        Assert.That(expires - clock.GetUtcNow(), Is.EqualTo(TimeSpan.FromSeconds(60)));
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.That(await store.TryRedeemAsync(Account, fresh, shared).ConfigureAwait(false), Is.True, "valid at 59 s");
        Assert.That(await store.TryRedeemAsync(Account, fresh, shared).ConfigureAwait(false), Is.False, "second redeem");

        var (old, _) = await store.IssueAsync(Account, shared).ConfigureAwait(false);
        clock.Now += TimeSpan.FromSeconds(60);
        Assert.That(await store.TryRedeemAsync(Account, old, shared).ConfigureAwait(false), Is.False, "expired at 60 s");
    }

    /// <summary>Many consumers at once: exactly one succeeds, in both store kinds.</summary>
    [Test]
    public async Task ConcurrentRedeemsHaveOneWinnerAsync()
    {
        var clock = new Clock();
        var memory = new WebLoginTicketStore(clock);
        var (ticket, _) = memory.Issue(Account);
        var wins = Enumerable.Range(0, 64).AsParallel().WithDegreeOfParallelism(16).Count(_ => memory.TryRedeem(Account, ticket));
        Assert.That(wins, Is.EqualTo(1), "memory store");

        var shared = new Shared(clock);
        var store = new WebLoginTicketStore(clock);
        var (second, _) = await store.IssueAsync(Account, shared).ConfigureAwait(false);
        var results = await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(async () => await store.TryRedeemAsync(Account, second, shared).ConfigureAwait(false)))).ConfigureAwait(false);
        Assert.That(results.Count(won => won), Is.EqualTo(1), "shared store");
    }

    /// <summary>The same invariants on the real PostgreSQL store (DELETE ... RETURNING), in a database of its own.</summary>
    [Test]
    public async Task PostgreSqlStoreInvariantsAsync()
    {
        var admin = Environment.GetEnvironmentVariable("HNMO_E2E_PG_ADMIN")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(admin))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to the connection string of a disposable PostgreSQL server.");
        }

        var builder = new NpgsqlConnectionStringBuilder(admin!);
        if (builder.Host is not ("127.0.0.1" or "localhost") || builder.Port == 55432)
        {
            Assert.Fail("The PostgreSQL test must run against the isolated loopback stack (not the folder's 55432).");
        }

        var database = "hnmo_rc_invariant_" + Guid.NewGuid().ToString("N")[..8];
        await using (var create = new NpgsqlConnection(admin))
        {
            await create.OpenAsync().ConfigureAwait(false);
            await using var command = create.CreateCommand();
            command.CommandText = $"CREATE DATABASE {database}";
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        try
        {
            builder.Database = database;
            var postgres = new PostgresSharedLoginTicketStore(builder.ToString());
            var clock = new Clock { Now = DateTimeOffset.UtcNow };
            var store = new WebLoginTicketStore(clock);

            var (ticket, _) = await store.IssueAsync(Account, postgres).ConfigureAwait(false);
            var winners = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(async () => await store.TryRedeemAsync(Account, ticket, postgres).ConfigureAwait(false)))).ConfigureAwait(false);
            Assert.That(winners.Count(won => won), Is.EqualTo(1), "two consumers at once: one wins");
            Assert.That(await store.TryRedeemAsync(Account, ticket, postgres).ConfigureAwait(false), Is.False, "second redeem");

            var (wrong, _) = await store.IssueAsync(Account, postgres).ConfigureAwait(false);
            Assert.That(await store.TryRedeemAsync("test400", wrong, postgres).ConfigureAwait(false), Is.False, "another account");
            Assert.That(await store.TryRedeemAsync(Account, wrong, postgres).ConfigureAwait(false), Is.False, "the refused redeem consumed the row");

            var (late, _) = await store.IssueAsync(Account, postgres).ConfigureAwait(false);
            clock.Now += TimeSpan.FromSeconds(61);
            Assert.That(await store.TryRedeemAsync(Account, late, postgres).ConfigureAwait(false), Is.False, "expired (the store's clock is 61 s later)");

            // The row is the hash, never the ticket.
            var (shown, _) = await store.IssueAsync(Account, postgres).ConfigureAwait(false);
            await using var read = new NpgsqlConnection(builder.ToString());
            await read.OpenAsync().ConfigureAwait(false);
            await using var select = read.CreateCommand();
            select.CommandText = "SELECT hash FROM public.hnmo_login_ticket";
            await using var reader = await select.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                Assert.That(reader.GetString(0), Does.Not.Contain(shown));
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlConnection(admin);
            await drop.OpenAsync().ConfigureAwait(false);
            await using var command = drop.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS {database} WITH (FORCE)";
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 29, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    private sealed class Shared(TimeProvider clock) : ISharedLoginTicketStore
    {
        private readonly ConcurrentDictionary<string, (string LoginName, DateTimeOffset ExpiresAtUtc)> _rows = new();

        public ValueTask AddAsync(string hash, string loginName, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default)
        {
            _ = clock;
            this._rows[hash] = (loginName, expiresAtUtc);
            return ValueTask.CompletedTask;
        }

        public ValueTask<(string LoginName, DateTimeOffset ExpiresAtUtc)?> TakeAsync(string hash, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._rows.TryRemove(hash, out var row) ? row : ((string, DateTimeOffset)?)null);
    }
}
