// <copyright file="Batch33OpenConnectionPreCommitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>Regression tests confirming non-coin relational saves classify OpenConnectionAsync failures as pre-commit refusals.</summary>
[TestFixture]
internal sealed class Batch33OpenConnectionPreCommitTests
{
    /// <summary>When OpenConnectionAsync throws a non-ConnectionRefused error (e.g. pool exhausted) on a non-coin save, LastSaveFailedBeforeCommit is true, HasIndeterminateCoinCommit is false, and nothing unopened is closed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenConnectionFailureSetsLastSaveFailedBeforeCommitAndDoesNotCloseUnopenedConnectionAsync()
    {
        await using var conn = new PoolExhaustedConnection { FailOpen = true };
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        var account = new Stored.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "pool_user",
            PasswordHash = "hash",
            EMail = "old@example.invalid",
        };
        db.Attach(account);
        account.EMail = "new@example.invalid";

        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync().ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(ex?.InnerException, Is.InstanceOf<TimeoutException>());
            Assert.That(context.LastSaveFailedBeforeCommit, Is.True, "OpenConnectionAsync failure must be flagged as pre-commit refusal.");
            Assert.That(context.HasIndeterminateCoinCommit, Is.False);
            Assert.That(conn.OpenAttempts, Is.EqualTo(1));
            Assert.That(conn.CloseCount, Is.Zero, "Must not close a connection that was never opened.");
        });

        // When pool recovers and no pending EF write hits NpgsqlDataReader cast, subsequent save succeeds and clears flag.
        conn.FailOpen = false;
        db.Entry(account).State = EntityState.Unchanged;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(context.LastSaveFailedBeforeCommit, Is.False);
            Assert.That(context.HasIndeterminateCoinCommit, Is.False);
        });
    }

    /// <summary>When a caller-owned transaction is already open, SaveOnceAsync does not open or close the connection.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ActiveTransactionSkipsOpenAndCloseConnectionAsync()
    {
        await using var conn = new PoolExhaustedConnection();
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        Assert.That(await context.RunSaveInTransactionAsync().ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(context.LastSaveFailedBeforeCommit, Is.False);
            Assert.That(context.HasIndeterminateCoinCommit, Is.False);
            Assert.That(conn.State, Is.EqualTo(ConnectionState.Closed));
        });
    }

    private sealed class TestEfContext(EntityDataContext context, IContextAwareRepositoryProvider provider)
        : EntityFrameworkContextBase(context, provider, NullLogger<TestEfContext>.Instance)
    {
        public ValueTask<bool> RunSaveInTransactionAsync()
            => this.SaveInTransactionAsync(prepare: null, complete: () => Task.CompletedTask, CancellationToken.None);
    }

    private sealed class PoolExhaustedConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        private string _connectionString = "Host=localhost;Database=pool_test;Username=u;Password=p";

        public bool FailOpen { get; set; }

        public int OpenAttempts { get; private set; }

        public int CloseCount { get; private set; }

        [AllowNull]
        public override string ConnectionString
        {
            get => this._connectionString;
            set => this._connectionString = value ?? string.Empty;
        }

        public override string Database => "pool_test";

        public override string DataSource => "localhost";

        public override string ServerVersion => "16.0";

        public override ConnectionState State => this._state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close()
        {
            this.CloseCount++;
            this._state = ConnectionState.Closed;
        }

        public override void Open()
        {
            this.OpenAttempts++;
            if (this.FailOpen)
            {
                throw new TimeoutException("The connection pool has been exhausted.");
            }

            this._state = ConnectionState.Open;
        }

        public override Task OpenAsync(CancellationToken cancellationToken)
        {
            this.Open();
            return Task.CompletedTask;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
            => new NoopTransaction(this, isolationLevel);

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }

    private sealed class NoopTransaction(PoolExhaustedConnection connection, IsolationLevel isolationLevel) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => isolationLevel;

        protected override DbConnection DbConnection => connection;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }
}
