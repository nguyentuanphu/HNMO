// <copyright file="Batch28CoinGrantGuardTests.cs" company="HNMO">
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

/// <summary>Regression tests guarding cross-season CashShopCoinGrant application with conditional <c>AND "AppliedAt" IS NULL</c> updates.</summary>
[TestFixture]
internal sealed class Batch28CoinGrantGuardTests
{
    /// <summary>Both PostgresSharedAccountStore and EF conditional mark SQL check <c>"AppliedAt" IS NULL</c>.</summary>
    [Test]
    public void ConditionalMarkAppliedSqlChecksAppliedAtIsNull()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedAccountStore.MarkGrantAppliedSql, Does.Contain("UPDATE data.\"CashShopCoinGrant\""));
            Assert.That(PostgresSharedAccountStore.MarkGrantAppliedSql, Does.Contain("AND \"AppliedAt\" IS NULL"));
            Assert.That(CashShopCoinGrantGuardHelper.ConditionalMarkAppliedSql, Does.Contain("UPDATE data.\"CashShopCoinGrant\""));
            Assert.That(CashShopCoinGrantGuardHelper.ConditionalMarkAppliedSql, Does.Contain("AND \"AppliedAt\" IS NULL"));
        });
    }

    /// <summary>CollectAndDetachAppliedGrants extracts only null-to-non-null AppliedAt transitions and clears EF modified flags.</summary>
    [Test]
    public void CollectAndDetachOnlyCapturesNullToAppliedTransitions()
    {
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql("Host=localhost;Database=unused").Options);
        var pendingGrant = new Stored.CashShopCoinGrant
        {
            Id = Guid.NewGuid(),
            AccountId = Guid.NewGuid(),
            Amount = 100,
            Reason = "pending",
            Reference = "ref-pending",
            CreatedAt = DateTime.UtcNow,
            AppliedAt = null,
        };
        var alreadyApplied = new Stored.CashShopCoinGrant
        {
            Id = Guid.NewGuid(),
            AccountId = Guid.NewGuid(),
            Amount = 50,
            Reason = "old",
            Reference = "ref-old",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            AppliedAt = DateTime.UtcNow.AddMinutes(-4),
        };
        db.Attach(pendingGrant);
        db.Attach(alreadyApplied);

        pendingGrant.AppliedAt = DateTime.UtcNow;
        pendingGrant.Reason = "updated";
        alreadyApplied.AppliedAt = DateTime.UtcNow;

        var marks = CashShopCoinGrantGuardHelper.CollectAndDetachAppliedGrants(db.ChangeTracker);
        Assert.Multiple(() =>
        {
            Assert.That(marks, Has.Count.EqualTo(1));
            Assert.That(marks[0].GrantId, Is.EqualTo(pendingGrant.Id));
            Assert.That(db.Entry(pendingGrant).Property(nameof(Stored.CashShopCoinGrant.AppliedAt)).IsModified, Is.False);
            Assert.That(db.Entry(pendingGrant).Property(nameof(Stored.CashShopCoinGrant.Reason)).IsModified, Is.True);
        });
    }

    /// <summary>When conditional grant UPDATE affects 0 rows (already applied by another season), SaveChangesAsync rolls back and restores both coin delta and grant state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ZeroRowsAffectedOnGrantMarkRefusesAndRollsBackSaveAsync()
    {
        await using var conn = new GrantScriptedConnection(grantRowsAffected: 0);
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        var account = new Stored.Account { Id = Guid.NewGuid(), LoginName = "gift_user", PasswordHash = "hash", WCoinC = 100 };
        var grant = new Stored.CashShopCoinGrant
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 50,
            Reference = "gift-1",
            Reason = "gift",
            CreatedAt = DateTime.UtcNow,
            AppliedAt = null,
        };
        db.Attach(account);
        db.Attach(grant);
        account.WCoinC = 150;
        grant.AppliedAt = DateTime.UtcNow;

        Assert.ThrowsAsync<PersistenceConflictException>(async () =>
            await context.SaveChangesAsync().ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(conn.LastGrantSql, Does.Contain("AND \"AppliedAt\" IS NULL"));
            Assert.That(conn.CommitCount, Is.Zero, "Transaction must not commit when grant was already applied.");
            Assert.That(conn.RollbackCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(100));
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).CurrentValue, Is.EqualTo(150));
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).IsModified, Is.True);
            Assert.That(db.Entry(grant).Property(nameof(Stored.CashShopCoinGrant.AppliedAt)).OriginalValue, Is.Null);
            Assert.That(db.Entry(grant).Property(nameof(Stored.CashShopCoinGrant.AppliedAt)).IsModified, Is.True);
        });
    }

    /// <summary>When conditional grant UPDATE affects 1 row, SaveChangesAsync commits both grant mark and coin delta together.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneRowAffectedOnGrantMarkCommitsBothGrantAndCoinsAsync()
    {
        await using var conn = new GrantScriptedConnection(grantRowsAffected: 1);
        using var db = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(conn).Options);
        var provider = new NonCachingRepositoryProvider(() => db);
        using var context = new TestEfContext(db, provider);

        var appliedAt = DateTime.UtcNow;
        var account = new Stored.Account { Id = Guid.NewGuid(), LoginName = "gift_ok", PasswordHash = "hash", WCoinC = 100 };
        var grant = new Stored.CashShopCoinGrant
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 50,
            Reference = "gift-2",
            Reason = "gift",
            CreatedAt = appliedAt.AddMinutes(-1),
            AppliedAt = null,
        };
        db.Attach(account);
        db.Attach(grant);
        account.WCoinC = 150;
        grant.AppliedAt = appliedAt;

        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(conn.LastGrantSql, Does.Contain("AND \"AppliedAt\" IS NULL"));
            Assert.That(conn.CommitCount, Is.EqualTo(1));
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).OriginalValue, Is.EqualTo(150));
            Assert.That(db.Entry(account).Property(nameof(Stored.Account.WCoinC)).IsModified, Is.False);
            Assert.That(db.Entry(grant).Property(nameof(Stored.CashShopCoinGrant.AppliedAt)).OriginalValue, Is.EqualTo(appliedAt));
            Assert.That(db.Entry(grant).Property(nameof(Stored.CashShopCoinGrant.AppliedAt)).IsModified, Is.False);
        });
    }

    private sealed class TestEfContext(EntityDataContext context, IContextAwareRepositoryProvider provider)
        : EntityFrameworkContextBase(context, provider, NullLogger<TestEfContext>.Instance)
    {
    }

    private sealed class GrantScriptedConnection(int grantRowsAffected) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        private string _connectionString = "Host=localhost;Database=scripted;Username=u;Password=p";

        public int GrantRowsAffected => grantRowsAffected;

        public string? LastGrantSql { get; set; }

        public int CommitCount { get; private set; }

        public int RollbackCount { get; private set; }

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
            this._state = ConnectionState.Open;
            return Task.CompletedTask;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
            => new ScriptedTransaction(this, isolationLevel);

        protected override DbCommand CreateDbCommand() => new ScriptedCommand(this);

        internal void OnCommit() => this.CommitCount++;

        internal void OnRollback() => this.RollbackCount++;
    }

    private sealed class ScriptedTransaction(GrantScriptedConnection connection, IsolationLevel isolationLevel) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => isolationLevel;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => connection.OnCommit();

        public override void Rollback() => connection.OnRollback();
    }

    private sealed class ScriptedCommand(GrantScriptedConnection connection) : DbCommand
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
                connection.LastGrantSql = this.CommandText;
                return connection.GrantRowsAffected;
            }

            return 0;
        }

        public override object? ExecuteScalar() => null;

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new ScriptedParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            if (this.CommandText.Contains("UPDATE data.\"Account\"", StringComparison.Ordinal))
            {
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
