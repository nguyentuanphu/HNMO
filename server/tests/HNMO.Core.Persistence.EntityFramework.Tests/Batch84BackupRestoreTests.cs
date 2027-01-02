// <copyright file="Batch84BackupRestoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Threading;

/// <summary>Tests Batch #84: BackupService manifest verification and rollback-on-midway-failure restore safety.</summary>
[TestFixture]
internal sealed class Batch84BackupRestoreTests
{
    private const string DbName = "hnmo_s6";

    /// <summary>Checksum mismatch refuses restore without touching the live database.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BadChecksumLeavesLiveDatabaseUntouchedAsync()
    {
        var originalData = "original-live-data"u8.ToArray();
        var backupData = "new-backup-data"u8.ToArray();
        var target = new FakeRestoreTarget(DbName, originalData);

        var result = await BackupService.RestoreDatabaseAsync(DbName, backupData, "deadbeef", target).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(target.Databases[DbName], Is.EqualTo(originalData));
            Assert.That(target.AcceptsConnections[DbName], Is.True);
            Assert.That(target.Databases, Has.Count.EqualTo(1));
        });
    }

    /// <summary>Successful restore replaces live data, leaves no leftover copies, and keeps connections open.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SuccessfulRestoreSwapsAndCleansUpAsync()
    {
        var originalData = "original-live-data"u8.ToArray();
        var backupData = "new-backup-data"u8.ToArray();
        var manifest = BackupService.CreateManifest(DbName, backupData, DateTimeOffset.UtcNow);
        var target = new FakeRestoreTarget(DbName, originalData);

        var result = await BackupService.RestoreDatabaseAsync(DbName, backupData, manifest.Sha256Hex, target).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.RolledBack, Is.False);
            Assert.That(target.Databases[DbName], Is.EqualTo(backupData));
            Assert.That(target.AcceptsConnections[DbName], Is.True);
            Assert.That(target.Databases, Has.Count.EqualTo(1));
        });
    }

    /// <summary>A restore failing halfway leaves the original database untouched and accepting connections.</summary>
    /// <param name="failStep">Which step throws mid-restore.</param>
    /// <returns>The task.</returns>
    [TestCase("load")]
    [TestCase("block")]
    [TestCase("rename-old")]
    [TestCase("rename-filled")]
    [TestCase("allow")]
    public async Task FailureMidWayLeavesOriginalDataUntouchedAsync(string failStep)
    {
        var originalData = "original-live-data"u8.ToArray();
        var backupData = "new-backup-data"u8.ToArray();
        var manifest = BackupService.CreateManifest(DbName, backupData, DateTimeOffset.UtcNow);
        var target = new FakeRestoreTarget(DbName, originalData) { FailOn = failStep };

        var result = await BackupService.RestoreDatabaseAsync(DbName, backupData, manifest.Sha256Hex, target).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.RolledBack, Is.True);
            Assert.That(target.Databases[DbName], Is.EqualTo(originalData));
            Assert.That(target.AcceptsConnections[DbName], Is.True);
            Assert.That(target.Databases, Has.Count.EqualTo(1));
        });
    }

    /// <summary>A failing drop of the temporary copy after rollback still reports RolledBack = true and CleanupSucceeded = false.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CleanupFailureAfterRollbackReportsBothSeparatelyAsync()
    {
        var originalData = "original-live-data"u8.ToArray();
        var backupData = "new-backup-data"u8.ToArray();
        var manifest = BackupService.CreateManifest(DbName, backupData, DateTimeOffset.UtcNow);
        var target = new FakeRestoreTarget(DbName, originalData) { FailOn = "rename-filled", FailDrop = true };

        var result = await BackupService.RestoreDatabaseAsync(DbName, backupData, manifest.Sha256Hex, target).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.RolledBack, Is.True);
            Assert.That(result.CleanupSucceeded, Is.False);
            Assert.That(result.CleanupError, Is.Not.Null.And.Not.Empty);
            Assert.That(target.Databases[DbName], Is.EqualTo(originalData));
            Assert.That(target.AcceptsConnections[DbName], Is.True);
            Assert.That(target.TerminatedBeforeRename, Is.GreaterThanOrEqualTo(2));
        });
    }

    private sealed class FakeRestoreTarget : IBackupRestoreTarget
    {
        private bool _failedOnce;

        public FakeRestoreTarget(string dbName, byte[] data)
        {
            this.Databases[dbName] = [.. data];
            this.AcceptsConnections[dbName] = true;
        }

        public Dictionary<string, byte[]> Databases { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, bool> AcceptsConnections { get; } = new(StringComparer.Ordinal);

        public string? FailOn { get; init; }

        public bool FailDrop { get; init; }

        public int TerminatedBeforeRename { get; private set; }

        public Task CreateDatabaseAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.MaybeFail("create");
            this.Databases[databaseName] = [];
            this.AcceptsConnections[databaseName] = true;
            return Task.CompletedTask;
        }

        public Task LoadPayloadAsync(string databaseName, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            this.MaybeFail("load");
            this.Databases[databaseName] = payload.ToArray();
            return Task.CompletedTask;
        }

        public Task BlockConnectionsAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.MaybeFail("block");
            this.AcceptsConnections[databaseName] = false;
            return Task.CompletedTask;
        }

        public Task TerminateConnectionsAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.TerminatedBeforeRename++;
            return Task.CompletedTask;
        }

        public Task AllowConnectionsAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.MaybeFail("allow");
            this.AcceptsConnections[databaseName] = true;
            return Task.CompletedTask;
        }

        public Task RenameDatabaseAsync(string fromName, string toName, CancellationToken cancellationToken)
        {
            if (fromName == DbName && toName.Contains("_old_", StringComparison.Ordinal))
            {
                this.MaybeFail("rename-old");
            }
            else if (fromName.Contains("_rst_", StringComparison.Ordinal) && toName == DbName)
            {
                this.MaybeFail("rename-filled");
            }

            this.Databases[toName] = this.Databases[fromName];
            this.Databases.Remove(fromName);
            this.AcceptsConnections[toName] = this.AcceptsConnections.GetValueOrDefault(fromName, true);
            this.AcceptsConnections.Remove(fromName);
            return Task.CompletedTask;
        }

        public Task DropDatabaseIfExistsAsync(string databaseName, CancellationToken cancellationToken)
        {
            if (this.FailDrop)
            {
                throw new InvalidOperationException("Simulated drop failure.");
            }

            this.Databases.Remove(databaseName);
            this.AcceptsConnections.Remove(databaseName);
            return Task.CompletedTask;
        }

        private void MaybeFail(string step)
        {
            if (!this._failedOnce && this.FailOn == step)
            {
                this._failedOnce = true;
                throw new InvalidOperationException($"Simulated failure at {step}.");
            }
        }
    }
}
