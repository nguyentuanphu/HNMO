// <copyright file="PreparedTransactionsOffPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// A host's own PostgreSQL with <c>max_prepared_transactions = 0</c>: the host is told, and a purchase gets an answer.
/// Needs a real PostgreSQL with that value: the one of <c>HNMO_TEST_POSTGRES</c> if it has it, else one which is started
/// from <c>HNMO_TEST_POSTGRES_BIN</c> or, when <c>HNMO_TEST_POSTGRES</c> is set, from the installed programs.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class PreparedTransactionsOffPostgresTests
{
    private const string Login = "noprep";

    private readonly string _database = "hnmo_noprep_" + Guid.NewGuid().ToString("N")[..8];
    private string? _bin;
    private string? _folder;
    private string _maintenance = string.Empty;
    private string _shared = string.Empty;

    /// <summary>Finds or starts the PostgreSQL, and makes a shared database with one account of 500 coins.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task StartAsync()
    {
        var given = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(given) && given.Contains('=') && await ConnectionConfigurator.DetectPreparedTransactionsAsync(given).ConfigureAwait(false) == 0)
        {
            this._maintenance = new NpgsqlConnectionStringBuilder(given) { Database = "postgres", Pooling = false }.ConnectionString;
        }
        else
        {
            this.StartOwn(!string.IsNullOrWhiteSpace(given));
        }

        this._shared = new NpgsqlConnectionStringBuilder(this._maintenance) { Database = this._database }.ConnectionString;
        await ExecuteAsync(this._maintenance, $"CREATE DATABASE {this._database}").ConfigureAwait(false);
        await new PostgresSharedAccountStore(this._shared, NullLoggerFactory.Instance).EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);
        await ExecuteAsync(
            this._shared,
            $"""
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "VaultPassword", "IsVaultExtended", "WCoinC")
            VALUES ('{Guid.NewGuid()}', '{Login}', '', '', '', now(), 0, 0, '', false, 500);
            """).ConfigureAwait(false);
    }

    /// <summary>Removes the database, and stops the PostgreSQL if it was started here.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task StopAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (this._shared.Length > 0)
        {
            await ExecuteAsync(this._maintenance, $"DROP DATABASE IF EXISTS {this._database} WITH (FORCE)").ConfigureAwait(false);
        }

        if (this._bin is not null && this._folder is not null)
        {
            Run(this._bin, "pg_ctl", "stop", "-D", Path.Combine(this._folder, "data"), "-m", "immediate", "-w");
            Directory.Delete(this._folder, recursive: true);
        }
    }

    /// <summary>The host reads at the start of the server what doesn't work and what to set, in both languages.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheHostIsToldAtTheStartAsync()
    {
        var logger = new LineLogger();
        try
        {
            await ConnectionConfigurator.WarnWithoutPreparedTransactionsAsync(this._shared, logger).ConfigureAwait(false);

            Assert.That(DatabaseConnectionLimits.PreparedTransactionsAreOff, Is.True);
            Assert.That(logger.Lines, Has.Count.EqualTo(1));
            Assert.That(logger.Lines[0], Does.Contain("Set max_prepared_transactions = 64").And.Contain("Hãy đặt max_prepared_transactions = 64"));

            // A database which can't be asked says nothing about the setting.
            await ConnectionConfigurator.WarnWithoutPreparedTransactionsAsync("Host=127.0.0.1;Port=1;Username=x;Database=x", logger).ConfigureAwait(false);
            Assert.That(DatabaseConnectionLimits.PreparedTransactionsAreOff, Is.False);
            Assert.That(logger.Lines, Has.Count.EqualTo(1));
        }
        finally
        {
            DatabaseConnectionLimits.PreparedTransactionsAreOff = false;
        }
    }

    /// <summary>A purchase in the cash shop gets an answer; no coins are taken and nothing is given, and the player can be saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task APurchaseIsAnsweredAndTakesNothingAsync()
    {
        var previous = SharedAccountStore.Current;
        SharedAccountStore.Current = new PostgresSharedAccountStore(this._shared, NullLoggerFactory.Instance);
        SeasonSharedAccounts.Reset();
        try
        {
            var player = await CashShopActionsTest.CreatePlayerAsync().ConfigureAwait(false);
            player.Account!.LoginName = Login;
            player.Account.WCoinC = 500;
            await SeasonSharedAccounts.RefreshCanonicalCoinsAsync(SharedAccountStore.Current, player.Account).ConfigureAwait(false);
            var actions = new CashShopActions();
            await actions.OpenAsync(player).ConfigureAwait(false);

            await actions.BuyAsync(player, CashShopActionsTest.OptionsPackage, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);

            CashShopActionsTest.GetView(player).Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.SaveFailed), Times.Once);
            Assert.That(player.Account.WCoinC, Is.EqualTo(500));
            Assert.That(await ScalarAsync(this._shared, """SELECT "WCoinC" FROM data."Account" """).ConfigureAwait(false), Is.EqualTo(500));
            Assert.That(await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account.GetId()).ConfigureAwait(false), Is.Empty);
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }
        finally
        {
            SharedAccountStore.Current = previous;
            SeasonSharedAccounts.Reset();
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql) => await ScalarAsync(connectionString, sql).ConfigureAwait(false);

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private static void Run(string bin, string tool, params string[] arguments)
    {
        // The output isn't read: the started PostgreSQL would keep it open.
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(bin, OperatingSystem.IsWindows() ? tool + ".exe" : tool), arguments) { UseShellExecute = false })!;
        Assert.That(process.WaitForExit(120_000) && process.ExitCode == 0, Is.True, tool);
    }

    private void StartOwn(bool mayUseInstalled)
    {
        var bin = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN");
        if (string.IsNullOrWhiteSpace(bin) && mayUseInstalled && Directory.Exists("/usr/lib/postgresql"))
        {
            bin = Directory.GetDirectories("/usr/lib/postgresql").Select(version => Path.Combine(version, "bin")).LastOrDefault(path => File.Exists(Path.Combine(path, "initdb")));
        }

        if (string.IsNullOrWhiteSpace(bin) || (!OperatingSystem.IsWindows() && Environment.UserName == "root"))
        {
            Assert.Ignore("Needs a PostgreSQL with max_prepared_transactions = 0 (HNMO_TEST_POSTGRES), or its programs and a user who isn't root.");
        }

        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        this._folder = Path.Combine(Path.GetTempPath(), this._database);
        var data = Path.Combine(this._folder, "data");
        Directory.CreateDirectory(this._folder);
        Run(bin!, "initdb", "-D", data, "-U", "postgres", "-A", "trust", "-E", "UTF8", "--locale=C", "--no-sync");
        this._bin = bin;
        var socket = OperatingSystem.IsWindows() ? string.Empty : $" -k {data}";
        Run(bin!, "pg_ctl", "start", "-D", data, "-l", Path.Combine(this._folder, "pg.log"), "-o", $"-p {port} -c listen_addresses=127.0.0.1 -c max_prepared_transactions=0 -c fsync=off{socket}", "-w");
        this._maintenance = $"Host=127.0.0.1;Port={port};Username=postgres;Database=postgres;Pooling=false";
    }

    private sealed class LineLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => this.Lines.Add(formatter(state, exception));
    }
}
