// <copyright file="SplitSeasonSixAndPreflightTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Focused tests for 1.0.9 i301 Slice 3: opt-in <c>hnmo_s6</c> mapping and <c>max_prepared_transactions</c> preflight gate.
/// </summary>
[TestFixture]
public class SplitSeasonSixAndPreflightTests
{
    /// <summary>Verifies <see cref="HnmoSeasonInstance.IsSplitSeasonSixEnabled(string?)"/> parses truthy and falsy values.</summary>
    /// <param name="raw">Raw environment variable value.</param>
    /// <param name="expected">Expected boolean result.</param>
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("0", false)]
    [TestCase("false", false)]
    [TestCase("no", false)]
    [TestCase("1", true)]
    [TestCase("true", true)]
    [TestCase(" YES ", true)]
    [TestCase("on", true)]
    public void IsSplitSeasonSixEnabledParsesValues(string? raw, bool expected)
    {
        Assert.That(HnmoSeasonInstance.IsSplitSeasonSixEnabled(raw), Is.EqualTo(expected));
    }

    /// <summary>Verifies legacy all-in-one S6 stays on <c>hnmo</c> while opt-in split S6 maps to <c>hnmo_s6</c>.</summary>
    [Test]
    public void DatabaseNameForAndSharedDatabaseNameSupportSplitSeasonSix()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s6", "hnmo"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s6", "hnmo", splitSeasonSix: false), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s6", "hnmo", splitSeasonSix: true), Is.EqualTo("hnmo_s6"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s6", "hnmo_s6", splitSeasonSix: true), Is.EqualTo("hnmo_s6"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s9", "hnmo", splitSeasonSix: false), Is.EqualTo("hnmo_s9"));

            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_s6"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_s9"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_arena"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_classic"), Is.EqualTo("hnmo"));
        });
    }

    /// <summary>Verifies <see cref="HnmoSeasonInstance.UsesSeparateSharedDatabase"/> keeps secondary/split semantics while <see cref="ConnectionConfigurator.RequiresPreparedTransactionsPreflight"/> only gates split/standalone mode.</summary>
    /// <param name="season">Season key.</param>
    /// <param name="splitS6">Split S6 flag.</param>
    /// <param name="standalone">Standalone Shared Host flag.</param>
    /// <param name="expectedSeparate">Expected <see cref="HnmoSeasonInstance.UsesSeparateSharedDatabase"/> result.</param>
    /// <param name="expectedPreflight">Expected <see cref="ConnectionConfigurator.RequiresPreparedTransactionsPreflight"/> result.</param>
    [TestCase("s6", false, false, false, false)]
    [TestCase("s6", true, false, true, true)]
    [TestCase("s6", false, true, false, false)]
    [TestCase("s6", true, true, true, true)]
    [TestCase("s9", false, false, true, false)]
    [TestCase("s9", true, false, true, true)]
    [TestCase("s9", false, true, true, true)]
    [TestCase("arena", false, false, true, false)]
    [TestCase("arena", false, true, true, true)]
    [TestCase("classic", false, false, true, false)]
    [TestCase("classic", false, true, true, true)]
    public void UsesSeparateSharedDatabaseAndPreflightAgree(string season, bool splitS6, bool standalone, bool expectedSeparate, bool expectedPreflight)
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.UsesSeparateSharedDatabase(season, splitS6), Is.EqualTo(expectedSeparate));
            Assert.That(ConnectionConfigurator.RequiresPreparedTransactionsPreflight(season, splitS6, standalone), Is.EqualTo(expectedPreflight));
        });
    }

    /// <summary>Verifies <see cref="ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString(string, string, bool)"/> keeps legacy S6 on <c>hnmo</c> and maps split S6 to <c>hnmo_s6</c>.</summary>
    [Test]
    public void SeasonConnectionStringMapsSplitSeasonSixOnlyWhenOptedIn()
    {
        const string baseConn = "Host=localhost;Port=5432;Database=hnmo;Username=postgres;Password=pass";
        var legacy = new NpgsqlConnectionStringBuilder(ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString("s6", baseConn, splitSeasonSix: false));
        var split = new NpgsqlConnectionStringBuilder(ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString("s6", baseConn, splitSeasonSix: true));

        Assert.Multiple(() =>
        {
            Assert.That(legacy.Database, Is.EqualTo("hnmo"));
            Assert.That(split.Database, Is.EqualTo("hnmo_s6"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName(split.Database!), Is.EqualTo("hnmo"));
        });
    }

    /// <summary>Verifies <see cref="ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(string, Func{string, CancellationToken, Task{int?}}, Microsoft.Extensions.Logging.ILogger?, CancellationToken)"/> fails closed when 0 and passes when &gt;= 1 or unknown.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EnsurePreparedTransactionsPreflightEnforcesZeroCheckAsync()
    {
        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(
                "Host=localhost",
                (_, _) => Task.FromResult<int?>(0),
                cancellationToken: CancellationToken.None).ConfigureAwait(false));
        Assert.That(ex!.Message, Does.Contain("max_prepared_transactions >= 1"));

        Assert.That(
            await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(
                "Host=localhost",
                (_, _) => Task.FromResult<int?>(64),
                cancellationToken: CancellationToken.None).ConfigureAwait(false),
            Is.EqualTo(64));

        Assert.That(
            await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(
                "Host=localhost",
                (_, _) => Task.FromResult<int?>(null),
                cancellationToken: CancellationToken.None).ConfigureAwait(false),
            Is.Null);
    }

    /// <summary>Runs <see cref="ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(string, CancellationToken)"/> against real PostgreSQL when <c>HNMO_TEST_POSTGRES</c> is set.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EnsurePreparedTransactionsAgainstRealPostgresAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString) || connectionString.Trim() == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run real PostgreSQL preflight tests.");
        }

        var detected = await ConnectionConfigurator.DetectPreparedTransactionsAsync(connectionString!, CancellationToken.None).ConfigureAwait(false);
        Assert.That(detected, Is.Not.Null);
        if (detected == 0)
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(connectionString!, CancellationToken.None).ConfigureAwait(false));
        }
        else
        {
            Assert.That(
                await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(connectionString!, CancellationToken.None).ConfigureAwait(false),
                Is.EqualTo(detected));
        }
    }
}
