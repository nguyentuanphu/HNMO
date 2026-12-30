// <copyright file="Batch29IndeterminateScopeTests.cs" company="HNMO">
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

/// <summary>Regression tests scoping HasIndeterminateCoinCommit strictly to failed commits containing coin deltas or grant marks.</summary>
[TestFixture]
internal sealed class Batch29IndeterminateScopeTests
{
    /// <summary>Case 1: DB refuses connection for a save WITH a coin delta -> HasIndeterminateCoinCommit is false and next save succeeds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectionRefusedWithCoinDeltaStaysOnlineAndNextSaveSucceedsAsync()
    {
        await using var conn = new ScriptedScopeConnection { FailBeginTx = true };
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        var account = new Stored.Account { Id = Guid.NewGuid(), LoginName = "conn_coin", PasswordHash = "hash", WCoinC = 100 };
        db.Attach(account);
        account.WCoinC = 140;

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync().ConfigureAwait(false));
        Assert.Multiple(() =>
        {
            Assert.That(context.HasIndeterminateCoinCommit, Is.False, "Refused connection before commit must not be indeterminate.");
            Assert.That(context.LastSaveFailedBeforeCommit, Is.True, "Refused connection before commit must set LastSaveFailedBeforeCommit.");
            Assert.That(conn.CoinUpdates, Is.Zero, "Coin update must not have run when connection was refused.");
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).IsModified, Is.True, "Coin dirty flag must be restored for retry.");
        });

        conn.FailBeginTx = false;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(context.HasIndeterminateCoinCommit, Is.False);
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(140));
            Assert.That(conn.CoinUpdates, Is.EqualTo(1));
        });
    }

    /// <summary>Case 2: DB refuses connection for a save WITHOUT coins -> HasIndeterminateCoinCommit is false and next save succeeds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectionRefusedWithoutCoinsStaysOnlineAndNextSaveSucceedsAsync()
    {
        await using var conn = new ScriptedScopeConnection { FailBeginTx = true };
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        // SaveInTransactionAsync opens a transaction before executing non-coin writes.
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.RunSaveInTransactionAsync(prepare: null, complete: () => Task.CompletedTask).ConfigureAwait(false));
        Assert.Multiple(() =>
        {
            Assert.That(context.HasIndeterminateCoinCommit, Is.False);
            Assert.That(context.LastSaveFailedBeforeCommit, Is.True);
        });

        conn.FailBeginTx = false;
        Assert.That(await context.RunSaveInTransactionAsync(prepare: null, complete: () => Task.CompletedTask).ConfigureAwait(false), Is.True);
        Assert.That(context.HasIndeterminateCoinCommit, Is.False);
    }

    /// <summary>Case 3: Save WITHOUT coins/gifts failing mid-commit -> HasIndeterminateCoinCommit is false and next save succeeds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NonCoinSaveMidCommitFailureStaysOnlineAndNextSaveSucceedsAsync()
    {
        await using var conn = new ScriptedScopeConnection { FailCommitOnce = true };
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.RunSaveInTransactionAsync(prepare: null, complete: () => Task.CompletedTask).ConfigureAwait(false));
        Assert.Multiple(() =>
        {
            Assert.That(context.HasIndeterminateCoinCommit, Is.False, "Non-coin mid-commit failure must not flag indeterminate coin commit.");
            Assert.That(context.LastSaveFailedBeforeCommit, Is.False);
        });

        conn.FailCommitOnce = false;
        Assert.That(await context.RunSaveInTransactionAsync(prepare: null, complete: () => Task.CompletedTask).ConfigureAwait(false), Is.True);
        Assert.That(context.HasIndeterminateCoinCommit, Is.False);
    }

    /// <summary>Case 4: Save WITH a coin delta failing during CommitAsync sets HasIndeterminateCoinCommit=true and is not retried.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CoinDeltaMidCommitFailureSetsIndeterminateAndDoesNotRetryAsync()
    {
        await using var conn = new ScriptedScopeConnection { FailCommitOnce = true };
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        var account = new Stored.Account { Id = Guid.NewGuid(), LoginName = "coin_mid", PasswordHash = "hash", WCoinC = 100 };
        db.Attach(account);
        account.WCoinC = 140;

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync().ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(context.HasIndeterminateCoinCommit, Is.True, "Coin commit failure after CommitAsync must set HasIndeterminateCoinCommit.");
            Assert.That(context.LastSaveFailedBeforeCommit, Is.False);
            Assert.That(conn.CoinUpdates, Is.EqualTo(1), "Must not retry coin delta after CommitAsync was attempted.");
        });
    }

    /// <summary>Case 4b: Save WITH a gift mark failing during CommitAsync sets HasIndeterminateCoinCommit=true and is not retried.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GrantMarkMidCommitFailureSetsIndeterminateAndDoesNotRetryAsync()
    {
        await using var conn = new ScriptedScopeConnection { FailCommitOnce = true };
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        var grant = new Stored.CashShopCoinGrant
        {
            Id = Guid.NewGuid(),
            AccountId = Guid.NewGuid(),
            Amount = 50,
            Reference = "grant-indet",
            Reason = "gift",
            CreatedAt = DateTime.UtcNow,
            AppliedAt = null,
        };
        db.Attach(grant);
        grant.AppliedAt = DateTime.UtcNow;

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync().ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(context.HasIndeterminateCoinCommit, Is.True, "Grant mark commit failure after CommitAsync must set HasIndeterminateCoinCommit.");
            Assert.That(context.LastSaveFailedBeforeCommit, Is.False);
            Assert.That(conn.GrantUpdates, Is.EqualTo(1), "Must not retry grant mark after CommitAsync was attempted.");
        });
    }

    private sealed class TestEfContext(EntityDataContext context, IContextAwareRepositoryProvider provider)
        : EntityFrameworkContextBase(context, provider, NullLogger<TestEfContext>.Instance)
    {
        public ValueTask<bool> RunSaveInTransactionAsync(Func<Task<bool>>? prepare, Func<Task> complete)
            => this.SaveInTransactionAsync(prepare, complete, CancellationToken.None);
    }

    private sealed class ScriptedScopeConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        private string _connectionString = "Host=localhost;Database=scripted;Username=u;Password=p";

        public bool FailBeginTx { get; set; }

        public bool FailCommitOnce { get; set; }

        public int CoinUpdates { get; private set; }

        public int GrantUpdates { get; private set; }

        [AllowNull]
        public override string ConnectionString
        {
            get => this._connectionString;
            set => this._connectionString = value ?? string.Empty;
        }

        public override string Database => "scripted";

        public override string DataSource => "localhost";

        public override string ServerVersion => "16.0";

        public override ConnectionState State => this._state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => this._state = ConnectionState.Closed;

        public override void Open() => this._state = ConnectionState.Open;

        public override Task OpenAsync(CancellationToken cancellationToken)
        {
            this.Open();
            return Task.CompletedTask;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            if (this.FailBeginTx)
            {
                throw new InvalidOperationException("Connection refused.");
            }

            return new ScriptedTransaction(this, isolationLevel);
        }

        protected override DbCommand CreateDbCommand() => new ScriptedCommand(this);

        internal void OnCommit()
        {
            if (this.FailCommitOnce)
            {
                throw new InvalidOperationException("Response lost during commit.");
            }
        }

        internal void OnCoinUpdate() => this.CoinUpdates++;

        internal void OnGrantUpdate() => this.GrantUpdates++;
    }

    private sealed class ScriptedTransaction(ScriptedScopeConnection connection, IsolationLevel isolationLevel) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => isolationLevel;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => connection.OnCommit();

        public override void Rollback()
        {
        }
    }

    private sealed class ScriptedCommand(ScriptedScopeConnection connection) : DbCommand
    {
        private readonly ScriptedParameters _parameters = new();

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

        public override int ExecuteNonQuery()
        {
            if (this.CommandText.Contains("UPDATE data.\"CashShopCoinGrant\"", StringComparison.Ordinal))
            {
                connection.OnGrantUpdate();
                return 1;
            }

            return 1;
        }

        public override object? ExecuteScalar() => 1;

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new ScriptedParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            if (this.CommandText.Contains("UPDATE data.\"Account\"", StringComparison.Ordinal)
                && this.CommandText.Contains("RETURNING", StringComparison.Ordinal))
            {
                connection.OnCoinUpdate();
                var dWc = Convert.ToInt32(this._parameters["dWCoinC"].Value);
                return new SingleRowReader(100 + dWc, 0, 0);
            }

            return new SingleRowReader(0, 0, 0, hasRow: false);
        }
    }

    private sealed class ScriptedParameter : DbParameter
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

    private sealed class ScriptedParameters : DbParameterCollection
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

    private sealed class SingleRowReader(int wc, int wp, int gp, bool hasRow = true) : DbDataReader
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
