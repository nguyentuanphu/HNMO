// <copyright file="Batch27CoinTxCommitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>Regression tests verifying coin deltas are only committed after caller-owned transactions commit and are restored on every non-commit exit.</summary>
[TestFixture]
internal sealed class Batch27CoinTxCommitTests
{
    /// <summary>PendingCoinDeltaBatch defers applying returned balances until Commit and restores dirty flags on Restore (both idempotent and mutually exclusive).</summary>
    [Test]
    public void PendingCoinDeltaBatchSettlesOnceAndDefersCommit()
    {
        using var db = CreateOfflineAccountContext();
        var account = TrackAccount(db, "batch_user", 100, 50, 20);
        account.WCoinC = 140;

        var pending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);
        var batch = new AccountCoinDeltaHelper.PendingCoinDeltaBatch(pending, [(pending[0], 640, 50, 20)]);
        var tracked = db.Entry(account);

        Assert.Multiple(() =>
        {
            Assert.That(batch.IsSettled, Is.False);
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(100), "OriginalValue must not change before outer commit.");
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.False, "IsModified stays detached while tx is open.");
        });

        batch.Commit();
        batch.Restore(); // Must be a no-op after Commit.
        Assert.Multiple(() =>
        {
            Assert.That(batch.IsSettled, Is.True);
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(640));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(640));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.False);
        });
    }

    /// <summary>After rollback without refund, OriginalValue and IsModified are restored so the next save computes the exact original delta.</summary>
    [Test]
    public void RollbackWithoutRefundPreservesOriginalDeltaForNextSave()
    {
        using var db = CreateOfflineAccountContext();
        var account = TrackAccount(db, "norefund_user", 100, 50, 10);
        account.WCoinC = 140; // +40

        var pending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);
        var batch = new AccountCoinDeltaHelper.PendingCoinDeltaBatch(pending, [(pending[0], 140, 50, 10)]);

        // Outer tx fails/rolls back -> Restore runs instead of Commit.
        batch.Restore();
        batch.Commit(); // Must be a no-op after Restore.

        var tracked = db.Entry(account);
        Assert.Multiple(() =>
        {
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(100));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(140));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.True);
        });

        var nextPending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);
        Assert.That(nextPending, Has.Count.EqualTo(1));
        Assert.That(nextPending[0].Delta.DeltaWCoinC, Is.EqualTo(40), "Next save must compute exact +40 delta.");
    }

    /// <summary>After rollback with refund, OriginalValue is restored so refunding back to 100 yields a zero delta on the next save (never -40).</summary>
    [Test]
    public void RollbackWithRefundYieldsZeroDeltaOnNextSave()
    {
        using var db = CreateOfflineAccountContext();
        var account = TrackAccount(db, "refund_user", 100, 50, 10);
        account.WCoinC = 140; // +40

        var pending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);
        var batch = new AccountCoinDeltaHelper.PendingCoinDeltaBatch(pending, [(pending[0], 140, 50, 10)]);

        batch.Restore();

        // Caller refunds in memory after rollback.
        account.WCoinC -= 40;
        var nextPending = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker);
        Assert.Multiple(() =>
        {
            Assert.That(nextPending, Is.Empty, "Refunding after rollback must compute net 0 delta.");
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).IsModified, Is.False);
        });
    }

    /// <summary>SaveInTransactionAsync restores coin delta state when complete() throws, and applies returned balances only after outer Commit succeeds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveInTransactionRestoresCoinDeltaWhenCompleteThrowsAsync()
    {
        await using var conn = new ScriptedDbConnection(failSecondCoinUpdate: false);
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestTxContext(db, provider);

        var account = TrackAccount(db, "tx_user", 100, 0, 0);
        account.WCoinC = 135; // +35

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.RunSaveInTransactionAsync(
                prepare: null,
                complete: () => throw new InvalidOperationException("Receipt insert failed.")).ConfigureAwait(false));

        var tracked = db.Entry(account);
        Assert.Multiple(() =>
        {
            Assert.That(conn.CommitCount, Is.Zero, "Outer transaction must not commit when complete() throws.");
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(100));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(135));
            Assert.That(tracked.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.True);
        });

        // Subsequent save with refund yields zero delta.
        account.WCoinC = 100;
        Assert.That(AccountCoinDeltaHelper.CollectAndDetachCoinProperties(db.ChangeTracker), Is.Empty);
    }

    /// <summary>When the second player's save fails in SavePairAtomicallyAsync, the first player's coin delta dirty mark and original value are restored.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavePairAtomicallyRestoresFirstPlayerCoinDeltaWhenSecondSaveFailsAsync()
    {
        await using var connA = new ScriptedDbConnection(failSecondCoinUpdate: true);
        await using var connB = new ScriptedDbConnection(failSecondCoinUpdate: false);
        connB.ForceClosedForPartner = true;
        using var dbA = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(connA).Options);
        using var dbB = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(connB).Options);
        var providerA = new NonCachingRepositoryProvider(() => dbA);
        var providerB = new NonCachingRepositoryProvider(() => dbB);
        using var ctxA = new TestTxContext(dbA, providerA);
        using var ctxB = new TestTxContext(dbB, providerB);

        var accA = TrackAccount(dbA, "pair_a", 200, 0, 0);
        var accB = TrackAccount(dbB, "pair_b", 50, 0, 0);
        accA.WCoinC = 170; // -30
        accB.WCoinC = 80;  // +30

        Assert.ThrowsAsync<PersistenceConflictException>(async () =>
            await ctxA.SavePairAtomicallyAsync(ctxB).ConfigureAwait(false));

        var trackedA = dbA.Entry(accA);
        var trackedB = dbB.Entry(accB);
        Assert.Multiple(() =>
        {
            Assert.That(connA.CommitCount, Is.Zero, "Shared transaction must not commit when partner save fails.");
            Assert.That(connA.RollbackCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(trackedA.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(200), "First player's original balance must be preserved.");
            Assert.That(trackedA.Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(170));
            Assert.That(trackedA.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.True, "First player's dirty mark must be restored.");
            Assert.That(trackedB.Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(50));
            Assert.That(trackedB.Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(80));
            Assert.That(trackedB.Property(nameof(Stored.Account.WCoinC)).IsModified, Is.True);
        });

        // Verify rollback-without-refund computes exact -30 for A on the next save.
        var nextA = AccountCoinDeltaHelper.CollectAndDetachCoinProperties(dbA.ChangeTracker);
        Assert.That(nextA, Has.Count.EqualTo(1));
        Assert.That(nextA[0].Delta.DeltaWCoinC, Is.EqualTo(-30));
    }

    /// <summary>When SaveChangesAsync encounters a non-rejected exception during local commit of coin deltas, it must not retry blindly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveChangesDoesNotRetryIndeterminateCoinCommitAsync()
    {
        await using var conn = new ScriptedDbConnection(failSecondCoinUpdate: false)
        {
            CommitException = new InvalidOperationException("Connection dropped during commit."),
        };
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestTxContext(db, provider);

        var account = TrackAccount(db, "indet_user", 100, 0, 0);
        account.WCoinC = 150;

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync().ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(conn.CoinUpdateExecutions, Is.EqualTo(1), "Indeterminate commit must never be retried automatically.");
            Assert.That(conn.CommitCount, Is.EqualTo(1));
        });
    }

    private static AccountContext CreateOfflineAccountContext()
    {
        var options = new DbContextOptionsBuilder<AccountContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options;
        return new AccountContext(options);
    }

    private static Stored.Account TrackAccount(DbContext db, string login, int wc, int wp, int gp)
    {
        var account = new Stored.Account
        {
            Id = Guid.NewGuid(),
            LoginName = login,
            PasswordHash = "hash",
            WCoinC = wc,
            WCoinP = wp,
            GoblinPoints = gp,
        };
        db.Attach(account);
        return account;
    }

    private sealed class TestTxContext(EntityDataContext context, IContextAwareRepositoryProvider provider)
        : EntityFrameworkContextBase(context, provider, NullLogger<TestTxContext>.Instance)
    {
        public ValueTask<bool> RunSaveInTransactionAsync(Func<Task<bool>>? prepare, Func<Task> complete)
            => this.SaveInTransactionAsync(prepare, complete, CancellationToken.None);
    }

    private sealed class ScriptedDbConnection(bool failSecondCoinUpdate) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        private string _connectionString = "Host=localhost;Database=scripted;Username=u;Password=p";

        public int CoinUpdateExecutions { get; private set; }

        public int CommitCount { get; private set; }

        public int RollbackCount { get; private set; }

        public bool ForceClosedForPartner { get; set; }

        public Exception? CommitException { get; set; }

        [AllowNull]
        public override string ConnectionString
        {
            get => this._connectionString;
            set => this._connectionString = value ?? string.Empty;
        }

        public override string Database => "scripted";

        public override string DataSource => "localhost";

        public override string ServerVersion => "16.0";

        public override ConnectionState State => this.ForceClosedForPartner ? ConnectionState.Closed : this._state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => this._state = ConnectionState.Closed;

        public override void Open() => this._state = ConnectionState.Open;

        public override Task OpenAsync(CancellationToken cancellationToken)
        {
            this._state = ConnectionState.Open;
            return Task.CompletedTask;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
            => new ScriptedDbTransaction(this, isolationLevel);

        protected override DbCommand CreateDbCommand() => new ScriptedDbCommand(this);

        internal (bool HasRow, int WCoinC, int WCoinP, int GoblinPoints) ExecuteCoinUpdate(DbParameterCollection parameters)
        {
            this.CoinUpdateExecutions++;
            if (failSecondCoinUpdate && this.CoinUpdateExecutions == 2)
            {
                return (false, 0, 0, 0);
            }

            var dWc = Convert.ToInt32(parameters["dWCoinC"].Value);
            var dWp = Convert.ToInt32(parameters["dWCoinP"].Value);
            var dGp = Convert.ToInt32(parameters["dGoblinPoints"].Value);
            return (true, 200 + dWc, dWp, dGp);
        }

        internal void OnCommit()
        {
            this.CommitCount++;
            if (this.CommitException is { } ex)
            {
                throw ex;
            }
        }

        internal void OnRollback() => this.RollbackCount++;
    }

    private sealed class ScriptedDbTransaction(ScriptedDbConnection connection, IsolationLevel isolationLevel) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => isolationLevel;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => connection.OnCommit();

        public override void Rollback() => connection.OnRollback();
    }

    private sealed class ScriptedDbCommand(ScriptedDbConnection connection) : DbCommand
    {
        private readonly ScriptedParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; } = connection;

        protected override DbParameterCollection DbParameterCollection => this._parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery() => 0;

        public override object? ExecuteScalar() => null;

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new ScriptedDbParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            if (this.CommandText.Contains("UPDATE data.\"Account\"", StringComparison.Ordinal))
            {
                var (hasRow, wc, wp, gp) = connection.ExecuteCoinUpdate(this._parameters);
                return new ScriptedDataReader(hasRow, wc, wp, gp);
            }

            return new ScriptedDataReader(false, 0, 0, 0);
        }
    }

    private sealed class ScriptedDbParameter : DbParameter
    {
        public override DbType DbType { get; set; }

        public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;

        public override bool IsNullable { get; set; }

        [AllowNull]
        public override string ParameterName { get; set; } = string.Empty;

        public override int Size { get; set; }

        [AllowNull]
        public override string SourceColumn { get; set; } = string.Empty;

        public override bool SourceColumnNullMapping { get; set; }

        public override object? Value { get; set; }

        public override void ResetDbType()
        {
        }
    }

    private sealed class ScriptedParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];

        public override int Count => this._items.Count;

        public override object SyncRoot => ((ICollection)this._items).SyncRoot;

        public override int Add(object value)
        {
            this._items.Add((DbParameter)value);
            return this._items.Count - 1;
        }

        public override void AddRange(Array values)
        {
            foreach (var v in values)
            {
                this._items.Add((DbParameter)v!);
            }
        }

        public override void Clear() => this._items.Clear();

        public override bool Contains(object value) => this._items.Contains((DbParameter)value);

        public override bool Contains(string value) => this._items.Any(x => x.ParameterName == value);

        public override void CopyTo(Array array, int index) => ((ICollection)this._items).CopyTo(array, index);

        public override IEnumerator GetEnumerator() => this._items.GetEnumerator();

        public override int IndexOf(object value) => this._items.IndexOf((DbParameter)value);

        public override int IndexOf(string parameterName) => this._items.FindIndex(x => x.ParameterName == parameterName);

        public override void Insert(int index, object value) => this._items.Insert(index, (DbParameter)value);

        public override void Remove(object value) => this._items.Remove((DbParameter)value);

        public override void RemoveAt(int index) => this._items.RemoveAt(index);

        public override void RemoveAt(string parameterName)
        {
            var idx = this.IndexOf(parameterName);
            if (idx >= 0)
            {
                this._items.RemoveAt(idx);
            }
        }

        protected override DbParameter GetParameter(int index) => this._items[index];

        protected override DbParameter GetParameter(string parameterName) => this._items[this.IndexOf(parameterName)];

        protected override void SetParameter(int index, DbParameter value) => this._items[index] = value;

        protected override void SetParameter(string parameterName, DbParameter value) => this._items[this.IndexOf(parameterName)] = value;
    }

    private sealed class ScriptedDataReader(bool hasRow, int wc, int wp, int gp) : DbDataReader
    {
        private readonly int[] _values = [wc, wp, gp];
        private bool _consumed;

        public override int FieldCount => 3;

        public override object this[int ordinal] => this._values[ordinal];

        public override object this[string name] => throw new NotSupportedException();

        public override int Depth => 0;

        public override bool HasRows => hasRow;

        public override bool IsClosed => false;

        public override int RecordsAffected => hasRow ? 1 : 0;

        public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

        public override byte GetByte(int ordinal) => throw new NotSupportedException();

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => throw new NotSupportedException();

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override string GetDataTypeName(int ordinal) => "integer";

        public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

        public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

        public override double GetDouble(int ordinal) => throw new NotSupportedException();

        public override IEnumerator GetEnumerator() => throw new NotSupportedException();

        public override Type GetFieldType(int ordinal) => typeof(int);

        public override float GetFloat(int ordinal) => throw new NotSupportedException();

        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

        public override short GetInt16(int ordinal) => throw new NotSupportedException();

        public override int GetInt32(int ordinal) => this._values[ordinal];

        public override long GetInt64(int ordinal) => this._values[ordinal];

        public override string GetName(int ordinal) => ordinal switch { 0 => "WCoinC", 1 => "WCoinP", _ => "GoblinPoints" };

        public override int GetOrdinal(string name) => name switch { "WCoinC" => 0, "WCoinP" => 1, _ => 2 };

        public override string GetString(int ordinal) => throw new NotSupportedException();

        public override object GetValue(int ordinal) => this._values[ordinal];

        public override int GetValues(object[] values)
        {
            values[0] = this._values[0];
            values[1] = this._values[1];
            values[2] = this._values[2];
            return 3;
        }

        public override bool IsDBNull(int ordinal) => false;

        public override bool NextResult() => false;

        public override bool Read()
        {
            if (!hasRow || this._consumed)
            {
                return false;
            }

            this._consumed = true;
            return true;
        }
    }
}
