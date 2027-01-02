using System.Net;
using System.Text;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class UpdateReadinessTests
{
    [Test]
    public async Task EvaluateAsync_ReadsRealValuesAndAllowsUpdateWithRunningPlayers()
    {
        var temp = Directory.CreateTempSubdirectory("hnmo-readiness-ok-");
        try
        {
            var pgData = Path.Combine(temp.FullName, "database");
            Directory.CreateDirectory(pgData);
            await File.WriteAllTextAsync(Path.Combine(pgData, "PG_VERSION"), "16\n");

            using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"players":12,"saved":0}""", Encoding.UTF8, "application/json"),
            }));

            var result = await UpdateReadiness.EvaluateAsync(
                temp.FullName,
                downloadBytes: 50L * 1024 * 1024,
                () => (true, 4L * 1024 * 1024 * 1024),
                pgData,
                _ => Task.FromResult(true),
                ct => UpdateReadiness.ProbeRunningPlayersAsync(http, ["http://127.0.0.1:18095"], "tok", ct),
                restoreInProgress: false,
                backupInProgress: false,
                isHostLocked: false,
                CancellationToken.None);

            Assert.That(result.FreeBytes, Is.EqualTo(4L * 1024 * 1024 * 1024));
            Assert.That(result.DatabaseVersion, Is.EqualTo("16"));
            Assert.That(result.DatabaseConfigured, Is.True);
            Assert.That(result.DatabaseUp, Is.True);
            Assert.That(result.RunningPlayers, Is.EqualTo(12));
            Assert.That(result.Blocked, Is.False);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Test]
    public async Task EvaluateAsync_BlocksWhenFreeSpaceIsTooLow()
    {
        var temp = Directory.CreateTempSubdirectory("hnmo-readiness-disk-");
        try
        {
            var result = await UpdateReadiness.EvaluateAsync(
                temp.FullName,
                downloadBytes: 200L * 1024 * 1024,
                () => (true, 100L * 1024 * 1024),
                databaseDirectory: null,
                _ => Task.FromResult(false),
                _ => Task.FromResult<int?>(0),
                restoreInProgress: false,
                backupInProgress: false,
                isHostLocked: false,
                CancellationToken.None);

            Assert.That(result.Blocked, Is.True);
            Assert.That(result.MessageKey, Is.EqualTo("insufficientDiskSpace"));
            Assert.That(result.MessageEn, Does.Contain($"({100.0 / 1024:0.0} GB free; about {600.0 / 1024:0.0} GB needed)"));
            Assert.That(result.MessageVi, Does.Contain($"(còn {100.0 / 1024:0.0} GB; cần khoảng {600.0 / 1024:0.0} GB)"));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Test]
    public async Task EvaluateAsync_BlocksWhenConfiguredDatabaseIsDown()
    {
        var temp = Directory.CreateTempSubdirectory("hnmo-readiness-db-");
        try
        {
            var pgData = Path.Combine(temp.FullName, "database");
            Directory.CreateDirectory(pgData);
            await File.WriteAllTextAsync(Path.Combine(pgData, "PG_VERSION"), "16\n");

            var result = await UpdateReadiness.EvaluateAsync(
                temp.FullName,
                downloadBytes: 50L * 1024 * 1024,
                () => (true, 4L * 1024 * 1024 * 1024),
                databaseDirectory: null,
                _ => Task.FromResult(false),
                _ => Task.FromResult<int?>(null),
                restoreInProgress: false,
                backupInProgress: false,
                isHostLocked: false,
                CancellationToken.None);

            Assert.That(result.Blocked, Is.True);
            Assert.That(result.MessageKey, Is.EqualTo("backupMissingDb"));
            Assert.That(result.DatabaseVersion, Is.EqualTo("16"));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Test]
    public async Task EvaluateAsync_DoesNotFalseBlockWhenNoDatabaseConfiguredAndServerStopped()
    {
        var temp = Directory.CreateTempSubdirectory("hnmo-readiness-demo-");
        try
        {
            var result = await UpdateReadiness.EvaluateAsync(
                temp.FullName,
                downloadBytes: 10L * 1024 * 1024,
                () => (false, 0),
                databaseDirectory: null,
                _ => Task.FromResult(false),
                _ => Task.FromResult<int?>(null),
                restoreInProgress: false,
                backupInProgress: false,
                isHostLocked: false,
                CancellationToken.None);

            Assert.That(result.Blocked, Is.False);
            Assert.That(result.DatabaseConfigured, Is.False);
            Assert.That(result.RunningPlayers, Is.Null);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Test]
    public async Task EvaluateAsync_ReportsExplicitMissingDatabaseFolderInsteadOfFallingBack()
    {
        var temp = Directory.CreateTempSubdirectory("hnmo-readiness-missing-db-");
        try
        {
            var leftoverDb = Path.Combine(temp.FullName, "database");
            Directory.CreateDirectory(leftoverDb);
            await File.WriteAllTextAsync(Path.Combine(leftoverDb, "PG_VERSION"), "16\n");
            var missingCustomDb = Path.Combine(temp.FullName, "other-drive-db");

            var result = await UpdateReadiness.EvaluateAsync(
                temp.FullName,
                downloadBytes: 50L * 1024 * 1024,
                () => (true, 4L * 1024 * 1024 * 1024),
                missingCustomDb,
                _ => Task.FromResult(true),
                _ => Task.FromResult<int?>(0),
                restoreInProgress: false,
                backupInProgress: false,
                isHostLocked: false,
                CancellationToken.None);

            Assert.That(result.DatabaseVersion, Is.Null);
            Assert.That(result.DatabaseConfigured, Is.True);
            Assert.That(result.DatabaseUp, Is.False);
            Assert.That(result.Blocked, Is.True);
            Assert.That(result.MessageKey, Is.EqualTo("backupMissingDb"));
            Assert.That(result.MessageEn, Does.Contain("configured database folder"));
            Assert.That(result.MessageVi, Does.Contain("thư mục cơ sở dữ liệu"));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Test]
    public async Task EvaluateAsync_BlocksWhenDatabaseDriveFreeSpaceIsTooLow()
    {
        var temp = Directory.CreateTempSubdirectory("hnmo-readiness-db-drive-");
        try
        {
            var pgData = Path.Combine(temp.FullName, "database");
            Directory.CreateDirectory(pgData);
            await File.WriteAllTextAsync(Path.Combine(pgData, "PG_VERSION"), "16\n");

            var result = await UpdateReadiness.EvaluateAsync(
                temp.FullName,
                downloadBytes: 200L * 1024 * 1024,
                () => (true, 20L * 1024 * 1024 * 1024),
                pgData,
                _ => Task.FromResult(true),
                _ => Task.FromResult<int?>(0),
                restoreInProgress: false,
                backupInProgress: false,
                isHostLocked: false,
                CancellationToken.None,
                databaseFreeSpaceProbe: () => (true, 100L * 1024 * 1024));

            Assert.That(result.Blocked, Is.True);
            Assert.That(result.MessageKey, Is.EqualTo("insufficientDiskSpace"));
            Assert.That(result.FreeBytes, Is.EqualTo(100L * 1024 * 1024));
            Assert.That(result.MessageEn, Does.Contain($"({100.0 / 1024:0.0} GB free; about {600.0 / 1024:0.0} GB needed)"));
            Assert.That(result.MessageVi, Does.Contain($"(còn {100.0 / 1024:0.0} GB; cần khoảng {600.0 / 1024:0.0} GB)"));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
