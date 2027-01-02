// <copyright file="ServerBootstrapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Formats.Tar;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.Web;
using NUnit.Framework;
using ZstdSharp;

namespace HNMO.Launcher.Tests;

[TestFixture]
public sealed class ServerBootstrapTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-bootstrap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public void IsSafeArchiveEntryPath_RejectsTraversalAndAbsolutePaths()
    {
        string staging = Path.Combine(this._tempDir, "pgdata.staging");
        Assert.That(PgDataTemplateUnpacker.IsSafeArchiveEntryPath("../evil", staging, out _), Is.False);
        Assert.That(PgDataTemplateUnpacker.IsSafeArchiveEntryPath("/etc/passwd", staging, out _), Is.False);
        Assert.That(PgDataTemplateUnpacker.IsSafeArchiveEntryPath(Environment.SystemDirectory, staging, out _), Is.False);
        Assert.That(PgDataTemplateUnpacker.IsSafeArchiveEntryPath("./PG_VERSION", staging, out string dest), Is.True);
        Assert.That(dest, Is.EqualTo(Path.Combine(staging, "PG_VERSION")));
    }

    [Test]
    public async Task TryUnpackAsync_GeneratesUniquePasswords_HardensPgHba_And_PreservesExistingCluster()
    {
        string templateDir = Path.Combine(this._tempDir, "template");
        Directory.CreateDirectory(templateDir);
        string archivePath = Path.Combine(templateDir, "pgdata-template.tar.zst");

        long uncompressedBytes = CreateMinimalTarZst(archivePath, "PG_VERSION", "16\n");
        string sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archivePath))).ToLowerInvariant();
        File.WriteAllText(Path.Combine(templateDir, "pgdata-template.meta.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            postgresVersion = "16.4",
            archiveFile = "pgdata-template.tar.zst",
            sha256,
            uncompressedBytes = Math.Max(4096, uncompressedBytes * 4),
            hnmoVersion = "1.1.0",
        }));

        string pg1 = Path.Combine(this._tempDir, "install1", "pgdata");
        string cfg1 = Path.Combine(this._tempDir, "install1", "config");
        var res1 = await PgDataTemplateUnpacker.TryUnpackAsync(templateDir, pg1, cfg1, "16.4", 2L * 1024 * 1024 * 1024);

        string pg2 = Path.Combine(this._tempDir, "install2", "pgdata");
        string cfg2 = Path.Combine(this._tempDir, "install2", "config");
        var res2 = await PgDataTemplateUnpacker.TryUnpackAsync(templateDir, pg2, cfg2, "16.4", 2L * 1024 * 1024 * 1024);

        Assert.That(res1.UsedTemplate, Is.True);
        Assert.That(res2.UsedTemplate, Is.True);
        Assert.That(res1.GeneratedAppPassword, Is.Not.Null.And.Not.EqualTo(res2.GeneratedAppPassword));
        Assert.That(File.ReadAllText(Path.Combine(pg1, "PG_VERSION")).Trim(), Is.EqualTo("16"));
        Assert.That(File.Exists(Path.Combine(pg1, PgDataTemplateUnpacker.ReadyMarkerFileName)), Is.True);

        string pgHba = File.ReadAllText(Path.Combine(pg1, "pg_hba.conf"));
        Assert.That(pgHba, Does.Contain("scram-sha-256"));
        Assert.That(pgHba, Does.Not.Contain("trust"));
        Assert.That(File.ReadAllBytes(Path.Combine(pg1, "pg_hba.conf"))[0], Is.EqualTo((byte)'#'), "PostgreSQL doesn't start with a byte order mark in this file");
        Assert.That(File.Exists(Path.Combine(cfg1, "pg-credentials.json")), Is.False, "Unused pg-credentials.json must not be written.");

        // Existing PG_VERSION must never be overwritten.
        var existingRes = await PgDataTemplateUnpacker.TryUnpackAsync(templateDir, pg1, cfg1, "16.4", 2L * 1024 * 1024 * 1024);
        Assert.That(existingRes.UsedTemplate, Is.False);
        Assert.That(existingRes.FallbackToLiveInit, Is.False);

        // Version mismatch falls back cleanly to live init.
        string pg3 = Path.Combine(this._tempDir, "install3", "pgdata");
        string cfg3 = Path.Combine(this._tempDir, "install3", "config");
        var mismatch = await PgDataTemplateUnpacker.TryUnpackAsync(templateDir, pg3, cfg3, "17.0", 2L * 1024 * 1024 * 1024);
        Assert.That(mismatch.UsedTemplate, Is.False);
        Assert.That(mismatch.FallbackToLiveInit, Is.True);
    }

    [Test]
    public void EmptySchemaRecoveryGuard_RefusesWhenPlayerDataExists_And_CapsRetries()
    {
        string stateDir = Path.Combine(this._tempDir, "state");

        var refuse = EmptySchemaRecoveryGuard.Evaluate(
            accountCount: 3,
            characterCount: 1,
            catalogSeedRowCount: 0,
            startupHitNoDataInstalledError: true,
            stateDir);
        Assert.That(refuse.Action, Is.EqualTo(EmptySchemaRecoveryAction.RefusePlayerDataPresent));

        var first = EmptySchemaRecoveryGuard.Evaluate(0, 0, 0, true, stateDir);
        Assert.That(first.Action, Is.EqualTo(EmptySchemaRecoveryAction.AutoReseed));

        var second = EmptySchemaRecoveryGuard.Evaluate(0, 0, 0, true, stateDir);
        Assert.That(second.Action, Is.EqualTo(EmptySchemaRecoveryAction.RetryLimitReached));
    }

    [Test]
    public void BuildRotateRoleSql_SetsBootstrapNoLogin_And_EscapesQuotes()
    {
        string sql = PgDataTemplateUnpacker.BuildRotateRoleSql("pa'ss");
        Assert.That(sql, Does.Contain("ALTER ROLE hnmo_bootstrap WITH NOLOGIN;"));
        Assert.That(sql, Does.Contain("CREATE ROLE postgres WITH SUPERUSER CREATEDB CREATEROLE LOGIN PASSWORD 'pa''ss';"));
    }

    [Test]
    public void BuildPgHbaContent_IncludesLocalRuleOnNonWindows()
    {
        string linuxHba = PgDataTemplateUnpacker.BuildPgHbaContent(isWindows: false);
        Assert.That(linuxHba, Does.Contain("local   all             all                                     scram-sha-256"));
        Assert.That(linuxHba, Does.Contain("127.0.0.1/32"));
        Assert.That(linuxHba, Does.Contain("::1/128"));
        Assert.That(linuxHba, Does.Not.Contain("trust"));

        string windowsHba = PgDataTemplateUnpacker.BuildPgHbaContent(isWindows: true);
        Assert.That(windowsHba, Does.Not.Contain("local   all"));
        Assert.That(windowsHba, Does.Contain("127.0.0.1/32"));
        Assert.That(windowsHba, Does.Contain("::1/128"));
    }

    [Test]
    public async Task TryUnpackAsync_WhenPasswordRotationFails_DoesNotWriteReadyMarker_And_FallsBack()
    {
        string templateDir = this.CreateTestTemplate("16.4");
        string pgDir = Path.Combine(this._tempDir, "fail-rotate", "pgdata");
        string cfgDir = Path.Combine(this._tempDir, "fail-rotate", "config");

        Assert.That(PgDataTemplateUnpacker.DetectSingleUserFailure(0, "ERROR: syntax error"), Is.Not.Null);
        Assert.That(PgDataTemplateUnpacker.DetectSingleUserFailure(0, "FATAL: password authentication failed"), Is.Not.Null);
        Assert.That(PgDataTemplateUnpacker.DetectSingleUserFailure(1, string.Empty), Is.Not.Null);
        Assert.That(PgDataTemplateUnpacker.DetectSingleUserFailure(0, "PostgreSQL stand-alone backend 16.4"), Is.Null);

        var res = await PgDataTemplateUnpacker.TryUnpackAsync(
            templateDir,
            pgDir,
            cfgDir,
            "16.4",
            2L * 1024 * 1024 * 1024,
            rotatePasswordAsync: (_, _, _) => throw new InvalidOperationException("FATAL: rotation failed"));

        Assert.That(res.UsedTemplate, Is.False);
        Assert.That(res.FallbackToLiveInit, Is.True);
        Assert.That(File.Exists(Path.Combine(pgDir, PgDataTemplateUnpacker.ReadyMarkerFileName)), Is.False);
        Assert.That(Directory.Exists(pgDir + ".staging"), Is.False);
        Assert.That(File.Exists(Path.Combine(cfgDir, "pg-credentials.json")), Is.False);
    }

    [Test]
    public async Task TryUnpackAsync_HandlesInterruptedPartialDirectoriesSafely()
    {
        string templateDir = this.CreateTestTemplate("16.4");

        // Partial pgdata directory without ready marker must not be overwritten.
        string partialPg = Path.Combine(this._tempDir, "partial", "pgdata");
        string partialCfg = Path.Combine(this._tempDir, "partial", "config");
        Directory.CreateDirectory(partialPg);
        string sentinelPath = Path.Combine(partialPg, "partial.tmp");
        File.WriteAllText(sentinelPath, "interrupted");

        var refused = await PgDataTemplateUnpacker.TryUnpackAsync(templateDir, partialPg, partialCfg, "16.4", 2L * 1024 * 1024 * 1024);
        Assert.That(refused.UsedTemplate, Is.False);
        Assert.That(refused.FallbackToLiveInit, Is.False);
        Assert.That(File.Exists(sentinelPath), Is.True);
        Assert.That(File.Exists(Path.Combine(partialPg, PgDataTemplateUnpacker.ReadyMarkerFileName)), Is.False);

        // Leftover staging directory from an interrupted unpack is cleaned up cleanly on retry.
        string retryPg = Path.Combine(this._tempDir, "retry", "pgdata");
        string retryCfg = Path.Combine(this._tempDir, "retry", "config");
        Directory.CreateDirectory(retryPg + ".staging");
        File.WriteAllText(Path.Combine(retryPg + ".staging", "stale.tmp"), "stale");

        var retried = await PgDataTemplateUnpacker.TryUnpackAsync(templateDir, retryPg, retryCfg, "16.4", 2L * 1024 * 1024 * 1024);
        Assert.That(retried.UsedTemplate, Is.True);
        Assert.That(File.Exists(Path.Combine(retryPg, PgDataTemplateUnpacker.ReadyMarkerFileName)), Is.True);
        Assert.That(File.Exists(Path.Combine(retryPg, "stale.tmp")), Is.False);
    }

    private string CreateTestTemplate(string postgresVersion)
    {
        string templateDir = Path.Combine(this._tempDir, $"template-{Guid.NewGuid():N}");
        Directory.CreateDirectory(templateDir);
        string archivePath = Path.Combine(templateDir, "pgdata-template.tar.zst");

        long uncompressedBytes = CreateMinimalTarZst(archivePath, "PG_VERSION", "16\n");
        string sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archivePath))).ToLowerInvariant();
        File.WriteAllText(Path.Combine(templateDir, "pgdata-template.meta.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            postgresVersion,
            archiveFile = "pgdata-template.tar.zst",
            sha256,
            uncompressedBytes = Math.Max(4096, uncompressedBytes * 4),
            hnmoVersion = "1.1.0",
        }));

        return templateDir;
    }

    private static long CreateMinimalTarZst(string archivePath, string fileName, string content)
    {
        using var tarBuffer = new MemoryStream();
        using (var writer = new TarWriter(tarBuffer, TarEntryFormat.Pax, leaveOpen: true))
        {
            var entry = new PaxTarEntry(TarEntryType.RegularFile, fileName);
            byte[] payload = Encoding.UTF8.GetBytes(content);
            entry.DataStream = new MemoryStream(payload);
            writer.WriteEntry(entry);
        }

        byte[] tarBytes = tarBuffer.ToArray();
        using var outFs = File.Create(archivePath);
        using var zstd = new CompressionStream(outFs);
        zstd.Write(tarBytes, 0, tarBytes.Length);
        return tarBytes.Length;
    }
}
