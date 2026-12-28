// <copyright file="PoolRound2AlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.LoginNames;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.LoginNames;
using HNMO.Startup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for AL's Round 2 pool files:
/// <see cref="GameConfigurationCopySource"/>, <see cref="LoginNameFiles"/>,
/// <see cref="LoginRenameCommand"/>, <see cref="WorldDataMoveCommand"/>,
/// <see cref="SettledAssetOperationProbe"/>, and <see cref="SharedCoinUpkeep"/>.
/// </summary>
[TestFixture]
public class PoolRound2AlTests
{
    [Test]
    public async Task GameConfigurationCopySource_ReadsSupportedTypesAndRejectsUnsupportedAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var map = new HNMO.Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Name = "Lorencia" };
        var config = new HNMO.Persistence.BasicModel.GameConfiguration();
        config.Maps.Add(map);

        using var source = new GameConfigurationCopySource(config, persistence);

        Assert.Multiple(async () =>
        {
            Assert.That(await source.GetOwnerAsync().ConfigureAwait(false), Is.SameAs(config));
            Assert.That(await ((IDataSource)source).GetOwnerAsync().ConfigureAwait(false), Is.SameAs(config));
            Assert.That(source.IsSupporting(typeof(GameMapDefinition)), Is.True);
            Assert.That(source.IsSupporting(typeof(string)), Is.False);
            Assert.That(source.GetAll<GameMapDefinition>(), Is.EquivalentTo(new[] { map }));
            Assert.That(source.Get(map.Id), Is.SameAs(map));
            Assert.That(source.Get(Guid.NewGuid()), Is.Null);
            Assert.Throws<ArgumentOutOfRangeException>(() => source.GetAll(typeof(string)));
        });

        await source.DiscardChangesAsync().ConfigureAwait(false);
        await source.ForceDiscardChangesAsync().ConfigureAwait(false);
        await source.InvalidateAsync().ConfigureAwait(false);
    }

    [Test]
    public void LoginNameFiles_VisitsAllFileKinds_HandlesBadJson_AndDetectsLockAndPaymentReports()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-round2-lnf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var settingsPath = Path.Combine(dir, "hnmo-settings.json");
            File.WriteAllText(settingsPath, """{"HostGameAccounts":["olduser"]}""");
            File.WriteAllText(Path.Combine(dir, "hnmo-worlds.json"), """{"Transfers":[{"AccountLogin":"olduser"}]}""");
            File.WriteAllText(Path.Combine(dir, TestAccountRegistry.FileName), """["olduser"]""");

            var importsDir = Path.Combine(dir, "import-backups");
            Directory.CreateDirectory(importsDir);
            File.WriteAllText(Path.Combine(importsDir, "backup1.json"), """{"CreatedAccountLogins":["olduser"]}""");

            foreach (var season in HnmoSeasonInstance.AllSeasons)
            {
                var seasonDir = Path.Combine(dir, season.Key);
                Directory.CreateDirectory(seasonDir);
                File.WriteAllText(Path.Combine(seasonDir, "hnmo-state.json"), """{"sections":{"multiVault.account":{"Login":"olduser"}}}""");
                File.WriteAllText(Path.Combine(seasonDir, "hnmo-state.json.bak"), "{not valid json");
            }

            File.WriteAllText(Path.Combine(dir, "hnmo-state.json"), "   ");

            var files = new LoginNameFiles(dir, settingsPath);
            Assert.That(files.HasOpenPaymentReport("olduser"), Is.False);

            var topupDir = Path.Combine(dir, "topup-reports");
            Directory.CreateDirectory(topupDir);
            File.WriteAllText(Path.Combine(topupDir, "r1.json"), """{"login":"OLDUSER"}""");
            Assert.That(files.HasOpenPaymentReport("olduser"), Is.True);

            var beforeWrite = new System.Collections.Generic.List<string>();
            var changed = files.Visit(
                (node, _) =>
                {
                    if (node is JsonArray arr && arr.Count > 0 && arr[0]?.GetValue<string>() == "olduser")
                    {
                        arr[0] = "newuser";
                        return true;
                    }

                    if (node is JsonObject obj && obj["HostGameAccounts"] is JsonArray h && h[0]?.GetValue<string>() == "olduser")
                    {
                        h[0] = "newuser";
                        return true;
                    }

                    return false;
                },
                write: true,
                beforeWrite: beforeWrite.Add);

            Assert.Multiple(() =>
            {
                Assert.That(changed, Does.Contain("hnmo-settings.json"));
                Assert.That(changed, Does.Contain(TestAccountRegistry.FileName));
                Assert.That(beforeWrite, Is.EqualTo(changed));
                Assert.That(File.ReadAllText(settingsPath), Does.Contain("newuser"));
            });

            using (var heldLock = SharedStateFile.Lock(settingsPath))
            {
                Assert.That(heldLock, Is.Not.Null);
                Assert.Throws<IOException>(() => files.Visit((_, _) => false, write: true));
            }

            File.WriteAllText(Path.Combine(dir, "hnmo-worlds.json"), "{broken");
            Assert.Throws<InvalidDataException>(() => files.Visit((_, _) => false, write: false));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    [NonParallelizable]
    public void LoginRenameCommand_ParsesArgumentsAndRejectsMissingDatabase()
    {
        using var _ = ConnectionConfigurator.UseTemporarily(new EmptyDatabaseSettingProvider());
        Assert.Multiple(() =>
        {
            Assert.That(LoginRenameCommand.IsAskedFor([LoginNameRun.Argument.ToUpperInvariant()]), Is.True);
            Assert.That(LoginRenameCommand.IsAskedFor(["--other"]), Is.False);
            Assert.That(LoginRenameCommand.FindBackup(["--other", $"{LoginNameRun.BackupArgument} b1.zip "]), Is.EqualTo("b1.zip"));
            Assert.That(LoginRenameCommand.FindBackup([$"{LoginNameRun.BackupArgument}   "]), Is.Null);
            Assert.That(LoginRenameCommand.FindBackup([]), Is.Null);
            Assert.Throws<InvalidOperationException>(() => LoginRenameCommand.CreateRun(NullLogger.Instance));
        });
    }

    [Test]
    [NonParallelizable]
    public async Task WorldDataMoveCommand_ParsesArgumentsAndRefusesWhenSplitS6NotConfiguredAsync()
    {
        using var _ = ConnectionConfigurator.UseTemporarily(new EmptyDatabaseSettingProvider());
        Assert.Multiple(() =>
        {
            Assert.That(WorldDataMoveCommand.Find(["--MOVE-WORLD-DATA"]), Is.False);
            Assert.That(WorldDataMoveCommand.Find(["--MOVE-WORLD-DATA-BACK"]), Is.True);
            Assert.That(WorldDataMoveCommand.Find(["--normal"]), Is.Null);
        });

        using var output = new StringWriter();
        var exitCode = await WorldDataMoveCommand.RunAsync(isWayBack: false, output, CancellationToken.None).ConfigureAwait(false);
        var text = output.ToString();

        Assert.Multiple(() =>
        {
            Assert.That(exitCode, Is.EqualTo(WorldDataMoveCommand.Refused));
            Assert.That(text, Does.Contain(WorldDataMove.LinePrefix));
            var jsonLine = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
            Assert.That(jsonLine.StartsWith(WorldDataMove.LinePrefix, StringComparison.Ordinal), Is.True);
            var parsed = JsonDocument.Parse(jsonLine[WorldDataMove.LinePrefix.Length..]);
            Assert.That(parsed.RootElement.GetProperty("result").GetProperty("ok").GetBoolean(), Is.False);
        });
    }

    [Test]
    public async Task SettledAssetOperationProbe_WaitForOpenWriter_ExecutesLockTimeoutAndProbeInsertAsync()
    {
        var opId = Guid.NewGuid();
        using var conn = new RecordingDbConnection();
        using var tx = conn.BeginTransaction();

        await SettledAssetOperationProbe.WaitForOpenWriterAsync(conn, tx, opId, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(conn.ExecutedCommands, Has.Count.EqualTo(2));
            Assert.That(conn.ExecutedCommands[0].Sql, Is.EqualTo($"SET LOCAL lock_timeout = '{SettledAssetOperationProbe.LockTimeoutMilliseconds}ms'"));
            Assert.That(conn.ExecutedCommands[1].Sql, Does.Contain("INSERT INTO data.\"AssetOperation\""));
            Assert.That(conn.ExecutedCommands[1].Parameters["id"], Is.EqualTo(opId));
        });
    }

    [Test]
    public async Task SharedCoinUpkeep_StartAndDispose_StopsCleanlyWithoutDatabaseAsync()
    {
        var upkeep = await SharedCoinUpkeep.StartAsync(
            "Host=127.0.0.1;Port=1;Database=hnmo;Username=postgres;Password=x",
            ownRealm: null,
            ownSeasonConnectionString: null,
            NullLogger.Instance,
            CancellationToken.None).ConfigureAwait(false);

        await upkeep.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class RecordingDbConnection : DbConnection
    {
        public System.Collections.Generic.List<(string Sql, Dictionary<string, object?> Parameters)> ExecutedCommands { get; } = [];

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => "test";

        public override string DataSource => "test";

        public override string ServerVersion => "1.0";

        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close()
        {
        }

        public override void Open()
        {
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new RecordingDbTransaction(this);

        protected override DbCommand CreateDbCommand() => new RecordingDbCommand(this);
    }

    private sealed class RecordingDbTransaction(DbConnection conn) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection DbConnection => conn;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }

    private sealed class RecordingDbCommand(RecordingDbConnection conn) : DbCommand
    {
        private readonly RecordingDbParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; } = conn;

        protected override DbParameterCollection DbParameterCollection => this._parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery()
        {
            var captured = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (DbParameter p in this._parameters)
            {
                captured[p.ParameterName] = p.Value;
            }

            conn.ExecutedCommands.Add((this.CommandText, captured));
            return 0;
        }

        public override object? ExecuteScalar() => null;

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new RecordingDbParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
    }

    private sealed class RecordingDbParameter : DbParameter
    {
        public override DbType DbType { get; set; }

        public override ParameterDirection Direction { get; set; }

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

    private sealed class RecordingDbParameterCollection : DbParameterCollection
    {
        private readonly System.Collections.Generic.List<DbParameter> _items = [];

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
                this.Add(v);
            }
        }

        public override void Clear() => this._items.Clear();

        public override bool Contains(object value) => this._items.Contains((DbParameter)value);

        public override bool Contains(string value) => this.IndexOf(value) >= 0;

        public override void CopyTo(Array array, int index) => ((ICollection)this._items).CopyTo(array, index);

        public override IEnumerator GetEnumerator() => this._items.GetEnumerator();

        public override int IndexOf(object value) => this._items.IndexOf((DbParameter)value);

        public override int IndexOf(string parameterName) => this._items.FindIndex(p => p.ParameterName == parameterName);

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

        protected override void SetParameter(string parameterName, DbParameter value)
        {
            var idx = this.IndexOf(parameterName);
            if (idx >= 0)
            {
                this._items[idx] = value;
            }
        }
    }

    private sealed class EmptyDatabaseSettingProvider : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = string.Empty, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
