// <copyright file="OpenCoinChangesTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using HNMO.Web;
using NUnit.Framework;

/// <summary>Tests of <see cref="OpenCoinChanges"/> without a database; the real one is in the PostgreSQL tests of the restore.</summary>
[TestFixture]
public class OpenCoinChangesTests
{
    /// <summary>A database which never answers ends the restore with a clear message, in English and Vietnamese, before anything is replaced.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ASilentDatabaseEndsTheRestoreWithAMessageAsync()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        var watch = Stopwatch.StartNew();
        InvalidOperationException? error = null;
        try
        {
            await OpenCoinChanges.SettleAsync("127.0.0.1", port, "postgres", "test", ["hnmo"], CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            error = ex;
        }

        Assert.Multiple(() =>
        {
            Assert.That(error?.Message, Does.Contain("nothing was restored").And.Contain("chưa khôi phục gì"));
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(30)));
        });
    }

    /// <summary>Stopping while checking open coin changes cancels immediately instead of waiting for connection or command timeouts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SettleStoppedOnLaunchCancelsImmediatelyWhenStoppedDuringWaitAsync()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        var watch = Stopwatch.StartNew();

        var canceled = false;
        try
        {
            await OpenCoinChanges.SettleStoppedOnLaunchAsync("127.0.0.1", port, "postgres", "test", "hnmo", cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        Assert.Multiple(() =>
        {
            Assert.That(canceled, Is.True);
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        });
    }
}
