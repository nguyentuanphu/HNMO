// <copyright file="Batch15SingleDbTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>Tests single-database detection and <c>max_prepared_transactions</c> startup diagnostics on <see cref="PostgresSharedAccountStore"/>.</summary>
[TestFixture]
internal sealed class Batch15SingleDbTests
{
    /// <summary>Connection strings targeting the same host, port, and database match regardless of casing, credentials, options, or default port.</summary>
    /// <param name="first">First connection string.</param>
    /// <param name="second">Second connection string.</param>
    /// <param name="expected">Whether both target the same database.</param>
    [TestCase(
        "Host=127.0.0.1;Database=hnmo;Username=u1;Password=p1",
        "Host=127.0.0.1;Port=5432;Database=HNMO;Username=u2;Password=p2;Pooling=false;Maximum Pool Size=10",
        true)]
    [TestCase(
        "Host=DB.LOCAL;Port=5432;Database=realm_s6;Options='-c lock_timeout=10000'",
        "Host=db.local;Database=realm_s6;SSL Mode=Prefer",
        true)]
    [TestCase(
        "Host=h1, h2;Port=5432;Database=hnmo",
        "Host=h1,h2;Database=hnmo",
        true)]
    [TestCase(
        "Host=127.0.0.1;Port=5432;Database=hnmo_s9",
        "Host=127.0.0.1;Port=5432;Database=hnmo",
        false)]
    [TestCase(
        "Host=127.0.0.1;Port=5432;Database=hnmo",
        "Host=127.0.0.1;Port=5433;Database=hnmo",
        false)]
    [TestCase(
        "Host=db1;Port=5432;Database=hnmo",
        "Host=db2;Port=5432;Database=hnmo",
        false)]
    [TestCase(null, "Host=127.0.0.1;Database=hnmo", false)]
    [TestCase("", "Host=127.0.0.1;Database=hnmo", false)]
    [TestCase("not a connection string", "Host=127.0.0.1;Database=hnmo", false)]
    public void TargetsSameDatabaseNormalizesConnectionTargets(string? first, string? second, bool expected)
        => Assert.That(PostgresSharedAccountStore.TargetsSameDatabase(first, second), Is.EqualTo(expected));

    /// <summary>Parses <c>SHOW max_prepared_transactions</c> values safely.</summary>
    /// <param name="raw">The raw string returned by PostgreSQL.</param>
    /// <param name="expected">The expected parsed value.</param>
    [TestCase("0", 0)]
    [TestCase(" 64 ", 64)]
    [TestCase("128", 128)]
    [TestCase("-1", null)]
    [TestCase("abc", null)]
    [TestCase("", null)]
    [TestCase(null, null)]
    public void ParseMaxPreparedTransactionsHandlesValidAndInvalidValues(string? raw, int? expected)
        => Assert.That(PostgresSharedAccountStore.ParseMaxPreparedTransactions(raw), Is.EqualTo(expected));

    /// <summary>Warns with actionable <c>postgresql.conf</c> guidance only when <c>max_prepared_transactions</c> is zero.</summary>
    [Test]
    public void BuildMaxPreparedTransactionsWarningMatchesExpectedGuidance()
    {
        var warning = PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarning(0);
        Assert.That(warning, Is.Not.Null);
        Assert.That(warning, Does.Contain("max_prepared_transactions").And.Contain("postgresql.conf").And.Contain("64"));
        Assert.That(PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarning(64), Is.Null);
        Assert.That(PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarning(null), Is.Null);
    }

    /// <summary>Unreachable databases are handled gracefully by <see cref="PostgresSharedAccountStore.CheckPreparedTransactionsAsync"/> without throwing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CheckPreparedTransactionsAsyncHandlesConnectionErrorSafelyAsync()
    {
        var store = new PostgresSharedAccountStore("Host=127.0.0.1;Port=1;Database=hnmo_unreachable;Username=u;Password=p;Timeout=1");
        var logger = new RecordingLogger();

        var result = await store.CheckPreparedTransactionsAsync(logger, CancellationToken.None).ConfigureAwait(false);
        Assert.That(result, Is.Null);
        Assert.That(logger.Warnings, Has.Count.EqualTo(1));
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }
}
