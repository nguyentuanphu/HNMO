// <copyright file="ControlV2ContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Contract and guard tests for <c>/api/control/v2/*</c> and <c>contracts/control-v2/</c> (i262 Slice 4).
/// </summary>
[TestFixture]
public sealed class ControlV2ContractTests
{
    private static readonly JsonSerializerOptions CamelJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly string[] FourRealms = ["s6", "s9", "arena", "classic"];

    /// <summary>Verifies all 4 canonical fixtures and serialized DTO payloads match required schema properties and 4-realm keys.</summary>
    [Test]
    public void SchemasAndFixtures_MatchSerializedV2PayloadsAcrossAllFourRealms()
    {
        var contractsDir = FindContractsDir();

        // 1. status
        var statusFixture = ReadJson(Path.Combine(contractsDir, "status.fixture.json"));
        var statusSchema = ReadJson(Path.Combine(contractsDir, "status.schema.json"));
        var statusDto = ControlV2Endpoints.BuildStatusResponse(
            "1.0.9",
            "http://100.64.0.10:8080/adminpanel/",
            "adminpanel",
            healthy: true,
            uptimeSeconds: 3600,
            new ControlV2DiskSummary(50_000_000_000, 100_000_000_000, 250_000_000, false),
            new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
            new ControlV2CrashWatchSummary(true, 0, 0),
            updateAvailable: false,
            new ControlV2HostWindowSummary(
                Maintenance: false,
                WeekendBoost: false,
                new ControlV2ScheduledRestartStatus(false, null, null, null)),
            [
                new ControlV2RealmStatus("s6", "Season 6.3", true, true, true, true, "ready", 12, 44406, 8095),
                new ControlV2RealmStatus("s9", "Season 9", true, true, true, true, "ready", 8, 44506, 8096),
                new ControlV2RealmStatus("arena", "Arena", true, true, true, true, "ready", 4, 44606, 8097),
                new ControlV2RealmStatus("classic", "Classic 0.97d", true, true, true, true, "ready", 5, 44706, 8098, 60, 1),
            ],
            new ControlV2SharedHostStatus(true, "running", true, true, 8095, 3600, 0));
        var statusJson = JsonSerializer.SerializeToElement(statusDto, CamelJson);
        AssertMatchesSchema(statusSchema, statusFixture, "status.fixture");
        AssertMatchesSchema(statusSchema, statusJson, "status.dto");
        Assert.That(statusJson.GetProperty("mode").GetString(), Is.EqualTo("shared"));
        var withoutSharedHost = JsonSerializer.SerializeToElement(statusDto with { Mode = "perSeason", SharedHost = null }, CamelJson);
        AssertMatchesSchema(statusSchema, withoutSharedHost, "status.dto without a shared program");
        var withCrashAndFaults = JsonSerializer.SerializeToElement(
            statusDto with
            {
                Healthy = false,
                CrashState = new ControlV2CrashState(true, "REALM_FAILED", "Season 9 stopped.", "Season 9 đã dừng.", new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero)),
                Faults = [new ControlV2FaultEntry("PORT_BLOCKED", "PORT_BLOCKED", "error", "44506", "Port 44506 blocked.", "Cổng 44506 bị chặn.", "Close other program.", "Đóng chương trình khác.")],
            },
            CamelJson);
        AssertMatchesSchema(statusSchema, withCrashAndFaults, "status.dto with crashState and faults");
        Assert.That(statusJson.GetProperty("realms").EnumerateArray().Select(r => r.GetProperty("realm").GetString()), Is.EqualTo(FourRealms));

        // 2. players
        var playersFixture = ReadJson(Path.Combine(contractsDir, "players.fixture.json"));
        var playersSchema = ReadJson(Path.Combine(contractsDir, "players.schema.json"));
        var playersDto = ControlV2Endpoints.BuildPlayersResponse(
            FourRealms,
            [
                new ControlV2PlayerEntry("s6", "KnightS6", "alice", "Lorencia", 0),
                new ControlV2PlayerEntry("s9", "WizardS9", "bob", "Noria", 0),
                new ControlV2PlayerEntry("arena", "DuelistAr", "carol", "Arena", 0),
                new ControlV2PlayerEntry("classic", "Elf97d", "dave", "Devias", 0),
            ]);
        var playersJson = JsonSerializer.SerializeToElement(playersDto, CamelJson);
        AssertMatchesSchema(playersSchema, playersFixture, "players.fixture");
        AssertMatchesSchema(playersSchema, playersJson, "players.dto");
        Assert.That(playersJson.GetProperty("realms").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(FourRealms));

        // 3. logs
        var logsFixture = ReadJson(Path.Combine(contractsDir, "logs.fixture.json"));
        var logsSchema = ReadJson(Path.Combine(contractsDir, "logs.schema.json"));
        var logsDto = ControlV2Endpoints.BuildLogsResponse(
            "all",
            [new LogFileEntry("server.log", 1024, "2026-12-20 10:00", false)],
            ["[s6] GameServer ready"]);
        var logsJson = JsonSerializer.SerializeToElement(logsDto, CamelJson);
        AssertMatchesSchema(logsSchema, logsFixture, "logs.fixture");
        AssertMatchesSchema(logsSchema, logsJson, "logs.dto");

        // 4. backups
        var backupsFixture = ReadJson(Path.Combine(contractsDir, "backups.fixture.json"));
        var backupsSchema = ReadJson(Path.Combine(contractsDir, "backups.schema.json"));
        var backupsDir = Directory.CreateTempSubdirectory("hnmo-v2-bak-");
        try
        {
            var zipFolder = Path.Combine(backupsDir.FullName, "backups");
            Directory.CreateDirectory(zipFolder);
            var zipPath = Path.Combine(zipFolder, "backup-20261220-000000.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using (var dbWriter = new StreamWriter(zip.CreateEntry("database.sql").Open()))
                {
                    dbWriter.Write("-- HNMO_DB_BEGIN hnmo\n-- HNMO_DB_BEGIN hnmo_s9\n-- HNMO_DB_BEGIN hnmo_arena\n-- HNMO_DB_BEGIN hnmo_classic\n");
                }

                using var writer = new StreamWriter(zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open());
                writer.Write(JsonSerializer.Serialize(new BackupContents(1, ["hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic"])));
            }

            var backupsDto = ControlV2Endpoints.BuildBackupsResponse(backupsDir.FullName);
            var backupsJson = JsonSerializer.SerializeToElement(backupsDto, CamelJson);
            AssertMatchesSchema(backupsSchema, backupsFixture, "backups.fixture");
            AssertMatchesSchema(backupsSchema, backupsJson, "backups.dto");
            Assert.That(backupsJson.GetProperty("backups")[0].GetProperty("realms").EnumerateArray().Select(r => r.GetString()), Is.EqualTo(FourRealms));
        }
        finally
        {
            backupsDir.Delete(recursive: true);
        }

        // 5. All Batch 1 & Batch 2 schemas and fixtures are valid JSON and pass schema validation.
        string[] extraContracts =
        [
            "error",
            "operation",
            "backup-create",
            "update",
            "update-trigger",
            "emergency-lock",
            "restore",
            "host-window",
        ];
        foreach (var name in extraContracts)
        {
            var schema = ReadJson(Path.Combine(contractsDir, $"{name}.schema.json"));
            var fixture = ReadJson(Path.Combine(contractsDir, $"{name}.fixture.json"));
            AssertMatchesSchema(schema, fixture, $"{name}.fixture");
        }

        // Verify host-window oneOf accepts countdown & cancel and rejects mixed/incomplete payloads.
        var hostWindowSchema = ReadJson(Path.Combine(contractsDir, "host-window.schema.json"));
        using (var countdownDoc = JsonDocument.Parse("""{"apiVersion":"v2","ok":true,"minutes":5,"scheduledRestart":{"active":true,"minutes":5,"targetUtc":"2026-12-20T00:05:00Z","remainingSeconds":300}}"""))
        {
            AssertMatchesSchema(hostWindowSchema, countdownDoc.RootElement, "host-window.countdown");
        }

        using (var cancelDoc = JsonDocument.Parse("""{"apiVersion":"v2","ok":true,"scheduledRestart":{"active":false,"minutes":null,"targetUtc":null,"remainingSeconds":null}}"""))
        {
            AssertMatchesSchema(hostWindowSchema, cancelDoc.RootElement, "host-window.cancel");
        }

        using (var badHostWindow = JsonDocument.Parse("""{"apiVersion":"v2","ok":true,"enabled":true,"minutes":5}"""))
        {
            Assert.That(ValidateSchema(hostWindowSchema, badHostWindow.RootElement, "$"), Is.Not.Empty);
        }

        using (var badScheduled = JsonDocument.Parse("""{"apiVersion":"v2","ok":true,"scheduledRestart":{"active":false}}"""))
        {
            Assert.That(ValidateSchema(hostWindowSchema, badScheduled.RootElement, "$"), Is.Not.Empty);
        }

        // Verify backup-create allows nullable databases array.
        var backupCreateSchema = ReadJson(Path.Combine(contractsDir, "backup-create.schema.json"));
        using (var nullDbsDoc = JsonDocument.Parse("""{"apiVersion":"v2","ok":true,"backup":{"fileName":"hnmo-backup-20261220-000000.zip","sizeBytes":10,"createdSydney":"2026-12-20 11:00:00","hasDatabaseDump":false,"databases":null},"summary":{"totalKept":1,"totalBytes":10,"removedCount":0},"databaseDump":false}"""))
        {
            AssertMatchesSchema(backupCreateSchema, nullDbsDoc.RootElement, "backup-create.null-dbs");
        }

        var errorSchema = ReadJson(Path.Combine(contractsDir, "error.schema.json"));
        var errorDto = ControlV2Endpoints.BuildErrorResponse(
            "insufficient_role",
            "This action requires the Administrator role.",
            "Thao tác này yêu cầu quyền Administrator.",
            new Dictionary<string, object?> { ["requiredRole"] = "Administrator", ["actualRole"] = "Operator" });
        AssertMatchesSchema(errorSchema, JsonSerializer.SerializeToElement(errorDto, CamelJson), "error.dto");

        var operationSchema = ReadJson(Path.Combine(contractsDir, "operation.schema.json"));
        var operationDto = ControlV2Endpoints.BuildOperationResponse(
            new ControlOperationResult(
                "op-test-1",
                "restart",
                "s6",
                "accepted",
                true,
                null,
                new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
                null));
        AssertMatchesSchema(operationSchema, JsonSerializer.SerializeToElement(operationDto, CamelJson), "operation.dto");
    }

    /// <summary>Verifies realm filter normalization, backup traversal guards, confirmation guards, and role hierarchy.</summary>
    [Test]
    public void Guards_RejectTraversalUnconfirmedActionsAndUnauthorizedRoles()
    {
        // Realm filter
        Assert.That(ControlV2Endpoints.TryNormalizeRealmFilter(null, out var fAll) && fAll == "all", Is.True);
        Assert.That(ControlV2Endpoints.TryNormalizeRealmFilter("s6", out var f6) && f6 == "s6", Is.True);
        Assert.That(ControlV2Endpoints.TryNormalizeRealmFilter("S9", out var f9) && f9 == "s9", Is.True);
        Assert.That(ControlV2Endpoints.TryNormalizeRealmFilter("arena", out var fa) && fa == "arena", Is.True);
        Assert.That(ControlV2Endpoints.TryNormalizeRealmFilter("classic", out var fc) && fc == "classic", Is.True);
        Assert.That(ControlV2Endpoints.TryNormalizeRealmFilter("invalid", out _), Is.False);

        // Path-traversal rejection on backup download
        Assert.That(ControlV2Endpoints.IsSafeBackupFileName("backup-20261220-000000.zip"), Is.True);
        Assert.That(ControlV2Endpoints.IsSafeBackupFileName("../secret.zip"), Is.False);
        Assert.That(ControlV2Endpoints.IsSafeBackupFileName("..\\secret.zip"), Is.False);
        Assert.That(ControlV2Endpoints.IsSafeBackupFileName("sub/backup.zip"), Is.False);
        Assert.That(ControlV2Endpoints.IsSafeBackupFileName("backup.sql"), Is.False);

        // Confirmation guards: machine name or non-default configured host label only (no fixed words, no confirm:true alone, no fileName).
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "localhost" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "localhost:8080" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "http://localhost:8080" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "127.0.0.2" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "::ffff:127.0.0.1" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "0.0.0.0" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "::" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "HNMO" }), Is.Null);
        Assert.That(ControlV2Endpoints.ResolveHostLabel(new HostSettings { PublicAddress = "play.example" }), Is.EqualTo("play.example"));

        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(null, "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(false, null), "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(true, null), "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(false, "LOCK"), "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(false, "  host-box  "), "play.example", "HOST-BOX"), Is.True);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(false, "play.example"), "play.example", "HOST-BOX"), Is.True);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(false, Environment.MachineName), null), Is.True);

        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(null, "a.zip", "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "wrong"), "a.zip", "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "a.zip"), "a.zip", "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "RESTORE"), "a.zip", "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "HOST-BOX"), "a.zip", "play.example", "HOST-BOX"), Is.True);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "play.example"), "a.zip", "play.example", "HOST-BOX"), Is.True);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", Environment.MachineName), "a.zip", null), Is.True);

        Assert.That(ControlV2Endpoints.IsRestartConfirmed(null, "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestartConfirmed(new ControlV2RestartRequest(false, "wrong"), "play.example", "HOST-BOX"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestartConfirmed(new ControlV2RestartRequest(true, null), "play.example", "HOST-BOX"), Is.True);
        Assert.That(ControlV2Endpoints.IsRestartConfirmed(new ControlV2RestartRequest(false, "host-box"), "play.example", "HOST-BOX"), Is.True);

        // Update notes localization fallback (never copies English-only notes into notesVi).
        var (enWithVi, viWithVi) = ControlV2Endpoints.ResolveUpdateNotes("English notes", "1.0.9", "1.0.9", "State EN", "Ghi chú tiếng Việt");
        Assert.That(enWithVi, Is.EqualTo("English notes"));
        Assert.That(viWithVi, Is.EqualTo("Ghi chú tiếng Việt"));

        var (enNoVi, viFallback) = ControlV2Endpoints.ResolveUpdateNotes("English only release note", "1.0.9", null, null, null);
        Assert.That(enNoVi, Is.EqualTo("English only release note"));
        Assert.That(viFallback, Is.Not.Null.And.Not.EqualTo("English only release note"));
        Assert.That(viFallback, Does.Contain("1.0.9"));

        var (emptyEn, emptyVi) = ControlV2Endpoints.ResolveUpdateNotes(null, null, null, null, null);
        Assert.That(emptyEn, Is.Null);
        Assert.That(emptyVi, Is.Null);

        // Role enforcement via ControlAccessPolicy
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-roles-");
        try
        {
            var store = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            var viewerToken = store.RedeemPairing(store.StartPairing("Viewer").Code, "ViewerDev", "100.64.0.2").Device!.Token;
            var opToken = store.RedeemPairing(store.StartPairing("Operator").Code, "OpDev", "100.64.0.3").Device!.Token;

            HttpContext MakeTs(string? token)
            {
                var ctx = new DefaultHttpContext();
                ctx.Connection.RemoteIpAddress = IPAddress.Parse("100.64.0.20");
                ctx.Request.Host = new HostString("hnmo.tailnet.ts.net:8080");
                if (token is not null)
                {
                    ctx.Request.Headers.Authorization = $"Bearer {token}";
                }

                return ctx;
            }

            Assert.That(ControlAccessPolicy.Authorize(MakeTs(null), "host-tok", store, null, ControlDeviceRole.Viewer).Allowed, Is.False);
            Assert.That(ControlAccessPolicy.Authorize(MakeTs(viewerToken), "host-tok", store, null, ControlDeviceRole.Viewer).Allowed, Is.True);
            Assert.That(ControlAccessPolicy.Authorize(MakeTs(viewerToken), "host-tok", store, null, ControlDeviceRole.Operator).Allowed, Is.False);
            Assert.That(ControlAccessPolicy.Authorize(MakeTs(viewerToken), "host-tok", store, null, ControlDeviceRole.Administrator).Allowed, Is.False);
            Assert.That(ControlAccessPolicy.Authorize(MakeTs(opToken), "host-tok", store, null, ControlDeviceRole.Operator).Allowed, Is.True);
            Assert.That(ControlAccessPolicy.Authorize(MakeTs(opToken), "host-tok", store, null, ControlDeviceRole.Administrator).Allowed, Is.False);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies the JSON Schema validator rejects wrong types, enums, ranges, formats, array lengths, and missing nested fields.</summary>
    [Test]
    public void SchemaValidator_RejectsContractViolations()
    {
        var contractsDir = FindContractsDir();
        var statusSchema = ReadJson(Path.Combine(contractsDir, "status.schema.json"));
        var statusFixture = ReadJson(Path.Combine(contractsDir, "status.fixture.json"));
        var playersSchema = ReadJson(Path.Combine(contractsDir, "players.schema.json"));
        var backupsSchema = ReadJson(Path.Combine(contractsDir, "backups.schema.json"));

        Assert.That(ValidateSchema(statusSchema, statusFixture, "$"), Is.Empty);

        var unknownSaveSizeJson = statusFixture.GetRawText()
            .Replace("\"saveBytes\": 250000000,", "\"saveBytes\": null,", StringComparison.Ordinal);
        using (var unknownDoc = JsonDocument.Parse(unknownSaveSizeJson))
        {
            Assert.That(ValidateSchema(statusSchema, unknownDoc.RootElement, "$"), Is.Empty);
        }

        var badStatusJson = statusFixture.GetRawText()
            .Replace("\"uptimeSeconds\": 3600", "\"uptimeSeconds\": -5", StringComparison.Ordinal)
            .Replace("\"adminPort\": 8095", "\"adminPort\": 99999", StringComparison.Ordinal)
            .Replace("\"lastBackupUtc\": \"2026-12-20T00:00:00Z\"", "\"lastBackupUtc\": \"not-a-timestamp\"", StringComparison.Ordinal)
            .Replace("\"saveBytes\": 250000000,", string.Empty, StringComparison.Ordinal);
        using (var doc = JsonDocument.Parse(badStatusJson))
        {
            var errors = ValidateSchema(statusSchema, doc.RootElement, "$");
            Assert.That(errors.Any(e => e.Contains("uptimeSeconds", StringComparison.Ordinal) && e.Contains("minimum", StringComparison.Ordinal)), Is.True);
            Assert.That(errors.Any(e => e.Contains("adminPort", StringComparison.Ordinal) && e.Contains("maximum", StringComparison.Ordinal)), Is.True);
            Assert.That(errors.Any(e => e.Contains("lastBackupUtc", StringComparison.Ordinal) && e.Contains("date-time", StringComparison.Ordinal)), Is.True);
            Assert.That(errors.Any(e => e.Contains("saveBytes", StringComparison.Ordinal)), Is.True);
        }

        using (var badPlayers = JsonDocument.Parse("""{"apiVersion":"v2","realms":["bogus"],"players":[]}"""))
        {
            var errors = ValidateSchema(playersSchema, badPlayers.RootElement, "$");
            Assert.That(errors.Any(e => e.Contains("enum", StringComparison.Ordinal)), Is.True);
        }

        using (var badBackups = JsonDocument.Parse("""{"apiVersion":"v1","totalBytes":1.5,"backups":[]}"""))
        {
            var errors = ValidateSchema(backupsSchema, badBackups.RootElement, "$");
            Assert.That(errors.Any(e => e.Contains("const", StringComparison.Ordinal)), Is.True);
            Assert.That(errors.Any(e => e.Contains("integer", StringComparison.Ordinal)), Is.True);
        }
    }

    /// <summary>Verifies log file guards reject Windows drive-relative/ADS/non-log paths and include rotated realm <c>.log.gz</c> archives.</summary>
    [Test]
    public void LogPathGuards_BlockDriveRelativeAndIncludeRotatedRealmArchives()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-logs-");
        try
        {
            var logsDir = Path.Combine(dir.FullName, "logs");
            Directory.CreateDirectory(logsDir);
            File.WriteAllText(Path.Combine(logsDir, "server.log"), "s6 active\n");
            File.WriteAllText(Path.Combine(logsDir, "server-s9.log"), "s9 active\n");

            Assert.That(ControlV2Endpoints.IsSafeLogFileName("server.log"), Is.True);
            Assert.That(ControlV2Endpoints.IsSafeLogFileName("server.2026-12-20.1.log.gz"), Is.True);
            Assert.That(ControlV2Endpoints.IsSafeLogFileName("D:secret.txt"), Is.False);
            Assert.That(ControlV2Endpoints.IsSafeLogFileName("D:server.log"), Is.False);
            Assert.That(ControlV2Endpoints.IsSafeLogFileName("server.log:stream"), Is.False);
            Assert.That(ControlV2Endpoints.IsSafeLogFileName("../server.log"), Is.False);
            Assert.That(ControlV2Endpoints.IsSafeLogFileName("notes.txt"), Is.False);

            Assert.That(RollingLogWriter.SearchLines(logsDir, "D:server.log", null), Is.Empty);
            Assert.That(RollingLogWriter.SearchLines(logsDir, "server.log:stream", null), Is.Empty);
            Assert.That(RollingLogWriter.SearchLines(logsDir, "server.log", null), Is.EqualTo(new[] { "s6 active" }));

            Assert.That(ControlV2Endpoints.IsLogFileForRealm("server.log", "server.log"), Is.True);
            Assert.That(ControlV2Endpoints.IsLogFileForRealm("server.2026-12-20.1.log.gz", "server.log"), Is.True);
            Assert.That(ControlV2Endpoints.IsLogFileForRealm("server-s9.log", "server.log"), Is.False);
            Assert.That(ControlV2Endpoints.IsLogFileForRealm("server-s9.2026-12-20.1.log.gz", "server.log"), Is.False);
            Assert.That(ControlV2Endpoints.IsLogFileForRealm("server-s9.2026-12-20.1.log.gz", "server-s9.log"), Is.True);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies <c>emergency-lock</c> checks HTTP success status codes and <c>status.adminUrl</c> uses <see cref="LauncherOptions.PrimaryAdminUrl"/>.</summary>
    [Test]
    public async Task EmergencyLockAndStatus_CheckMaintenanceStatusCodeAndPrimaryAdminUrlAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-lock-");
        try
        {
            var hostToken = "test-v2-host-token";
            var options = new LauncherOptions
            {
                HostSetupToken = hostToken,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
                AdminUrl = "http://127.0.0.1:18095",

                // Nothing listens there; a database on the usual port would count as kept up.
                DatabasePort = 1,
            };

            var observed = new List<string>();
            using var http = new HttpClient(new StubHandler(req =>
            {
                observed.Add(req.RequestUri!.ToString());
                if (req.RequestUri.AbsoluteUri.Contains(":18096/", StringComparison.Ordinal)
                    && req.RequestUri.AbsolutePath == "/api/internal/host-window/maintenance")
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
            }));

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            var updater = new HnmoUpdater(dir.FullName, dir.FullName, 8080, 18096, app.Services.GetRequiredService<IHttpClientFactory>(), NullLogger.Instance);
            var devices = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            ControlV2Endpoints.Map(
                app,
                launcher: null,
                options,
                dir.FullName,
                dir.FullName,
                http,
                updater,
                readiness: null,
                devices,
                () => null,
                NullLogger.Instance,
                getWebsiteAdminPath: _ => Task.FromResult<string?>("/custom-admin"),
                detectTailscaleIp: () => null);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostToken);

                using var statusResp = await client.GetAsync("/api/control/v2/status");
                Assert.That((int)statusResp.StatusCode, Is.EqualTo(200));
                using var statusDoc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync());
                AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "status.schema.json")), statusDoc.RootElement, "status.http");
                Assert.That(statusDoc.RootElement.GetProperty("adminUrl").GetString(), Is.EqualTo(options.PrimaryAdminUrl));
                Assert.That(statusDoc.RootElement.GetProperty("websiteAdminPath").GetString(), Is.EqualTo("custom-admin"));
                Assert.That(statusDoc.RootElement.GetProperty("hostWindow").GetProperty("maintenance").GetBoolean(), Is.False);
                Assert.That(statusDoc.RootElement.GetProperty("hostWindow").GetProperty("weekendBoost").GetBoolean(), Is.False);
                Assert.That(statusDoc.RootElement.GetProperty("hostWindow").GetProperty("scheduledRestart").GetProperty("active").GetBoolean(), Is.False);

                using var unconfirmedLockResp = await client.PostAsync(
                    "/api/control/v2/emergency-lock",
                    new StringContent("{\"confirm\":true}", Encoding.UTF8, "application/json"));
                Assert.That((int)unconfirmedLockResp.StatusCode, Is.EqualTo(400));
                await AssertErrorEnvelopeAsync(unconfirmedLockResp, "confirmation_required");

                using var fixedWordLockResp = await client.PostAsync(
                    "/api/control/v2/emergency-lock",
                    new StringContent("{\"confirmText\":\"LOCK\"}", Encoding.UTF8, "application/json"));
                Assert.That((int)fixedWordLockResp.StatusCode, Is.EqualTo(400));
                await AssertErrorEnvelopeAsync(fixedWordLockResp, "confirmation_required");

                HostRestartCountdown.Start(5, (_, _) => Task.CompletedTask, _ => Task.CompletedTask);
                var lockConfirm = JsonSerializer.Serialize(new { confirmText = Environment.MachineName });
                using var lockResp = await client.PostAsync(
                    "/api/control/v2/emergency-lock",
                    new StringContent(lockConfirm, Encoding.UTF8, "application/json"));
                Assert.That((int)lockResp.StatusCode, Is.EqualTo(500));
                Assert.That(HostRestartCountdown.StatusSnapshot().Active, Is.False);
                using var lockDoc = JsonDocument.Parse(await lockResp.Content.ReadAsStringAsync());
                AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "emergency-lock.schema.json")), lockDoc.RootElement, "emergency-lock.http");
                Assert.That(lockDoc.RootElement.GetProperty("locked").GetBoolean(), Is.False);
                Assert.That(lockDoc.RootElement.GetProperty("databaseKeptUp").GetBoolean(), Is.False);
                Assert.That(lockDoc.RootElement.GetProperty("maintenanceRealms").GetArrayLength(), Is.EqualTo(0));
                Assert.That(
                    lockDoc.RootElement.GetProperty("errors").EnumerateArray().Select(e => e.GetString()).ToArray(),
                    Has.Some.Contains("HTTP 500"));
                Assert.That(observed.Any(u => u.Contains(":18096/api/internal/host-window/maintenance", StringComparison.Ordinal)), Is.True);
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies <see cref="ControlEndpoints.ReadBoundedRequestBodyAsync"/> parses chunked bodies and rejects oversized payloads.</summary>
    [Test]
    public async Task ReadBoundedRequestBodyAsync_HandlesChunkedAndRejectsOversizedBodiesAsync()
    {
        var smallJson = "{\"role\":\"Operator\"}"u8.ToArray();
        var chunked = new DefaultHttpContext();
        chunked.Request.ContentLength = null;
        chunked.Request.Body = new MemoryStream(smallJson);
        var (smallTooLarge, smallBody) = await ControlEndpoints.ReadBoundedRequestBodyAsync(chunked.Request, 4096, CancellationToken.None);
        Assert.That(smallTooLarge, Is.False);
        Assert.That(smallBody, Is.EqualTo(smallJson));

        var oversizedChunked = new DefaultHttpContext();
        oversizedChunked.Request.ContentLength = null;
        oversizedChunked.Request.Body = new MemoryStream(new byte[4097]);
        var (bigTooLarge, _) = await ControlEndpoints.ReadBoundedRequestBodyAsync(oversizedChunked.Request, 4096, CancellationToken.None);
        Assert.That(bigTooLarge, Is.True);

        var declaredBig = new DefaultHttpContext();
        declaredBig.Request.ContentLength = 5000;
        declaredBig.Request.Body = new MemoryStream(smallJson);
        var (declaredTooLarge, _) = await ControlEndpoints.ReadBoundedRequestBodyAsync(declaredBig.Request, 4096, CancellationToken.None);
        Assert.That(declaredTooLarge, Is.True);
    }

    /// <summary>Verifies Batch 1 error envelopes, role enforcement (incl. C3 backup download), all 10 new v2 routes, notesVi, and no raw exception leaks.</summary>
    [Test]
    public async Task V2Routes_EnforceCanonicalErrorEnvelopesRolesAndContractsAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-batch1-");
        try
        {
            HostRecentEvents.ClearForTests();
            var hostToken = "test-v2-batch1-token";
            var options = new LauncherOptions
            {
                HostSetupToken = hostToken,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
                AdminUrl = "http://127.0.0.1:18095",
                DatabasePort = 1,
            };

            // Seed real Vietnamese update notes in save/updates/host-update.json.
            var updatesDir = Path.Combine(dir.FullName, "updates");
            Directory.CreateDirectory(updatesDir);
            File.WriteAllText(
                Path.Combine(updatesDir, HostUpdateService.StateFileName),
                JsonSerializer.Serialize(new HostUpdateState
                {
                    LatestVersion = "1.0.9",
                    NotesEn = "Faster startup.",
                    NotesVi = "Khởi động nhanh hơn.",
                }));

            // Seed a real valid backup and a corrupt backup (to verify restore_failed never leaks raw exception text).
            var backupsDir = Path.Combine(dir.FullName, "backups");
            Directory.CreateDirectory(backupsDir);
            var validBackup = ControlOperations.CreateBackupZip(dir.FullName);

            var devices = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            var viewerToken = devices.RedeemPairing(devices.StartPairing("Viewer").Code, "ViewerDev", "100.64.0.2").Device!.Token;
            var opToken = devices.RedeemPairing(devices.StartPairing("Operator").Code, "OpDev", "100.64.0.3").Device!.Token;
            var adminToken = devices.RedeemPairing(devices.StartPairing("Administrator").Code, "AdminDev", "100.64.0.4").Device!.Token;

            using var http = new HttpClient(new StubHandler(req =>
            {
                if (req.RequestUri!.AbsoluteUri.Contains(":18096/", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
            }));

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            var updater = new HnmoUpdater(dir.FullName, dir.FullName, 8080, 18095, app.Services.GetRequiredService<IHttpClientFactory>(), NullLogger.Instance);
            ControlV2Endpoints.Map(app, launcher: null, options, dir.FullName, dir.FullName, http, updater, readiness: null, devices, () => null, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };

                HttpRequestMessage MakeReq(HttpMethod method, string path, string? bearer = null, string? body = null, bool spoofXff = false)
                {
                    var req = new HttpRequestMessage(method, path);
                    if (bearer is not null)
                    {
                        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
                    }

                    if (spoofXff)
                    {
                        req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.9");
                    }

                    if (body is not null)
                    {
                        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                    }

                    return req;
                }

                // 401 unauthorized (never empty body)
                using (var resp = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/status")))
                {
                    Assert.That((int)resp.StatusCode, Is.EqualTo(401));
                    await AssertErrorEnvelopeAsync(resp, "unauthorized");
                }

                // 403 forbidden_peer (spoofed forwarding header from untrusted loopback)
                using (var resp = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/status", adminToken, spoofXff: true)))
                {
                    Assert.That((int)resp.StatusCode, Is.EqualTo(403));
                    await AssertErrorEnvelopeAsync(resp, "forbidden_peer");
                }

                // 403 insufficient_role with requiredRole & actualRole details across Viewer -> Operator routes
                (HttpMethod Method, string Path)[] opRoutes =
                [
                    (HttpMethod.Post, "/api/control/v2/realms/s6/start"),
                    (HttpMethod.Post, "/api/control/v2/realms/s6/stop"),
                    (HttpMethod.Post, "/api/control/v2/realms/s6/restart"),
                    (HttpMethod.Get, "/api/control/v2/logs"),
                    (HttpMethod.Post, "/api/control/v2/backups"),
                    (HttpMethod.Post, "/api/control/v2/host-window/maintenance"),
                    (HttpMethod.Post, "/api/control/v2/host-window/weekend-boost"),
                    (HttpMethod.Post, "/api/control/v2/host-window/restart-countdown"),
                    (HttpMethod.Post, "/api/control/v2/host-window/restart-countdown/cancel"),
                ];
                foreach (var (method, path) in opRoutes)
                {
                    using var resp = await client.SendAsync(MakeReq(method, path, viewerToken, method == HttpMethod.Post ? "{}" : null));
                    Assert.That((int)resp.StatusCode, Is.EqualTo(403), $"{method} {path} must reject Viewer");
                    var err = await AssertErrorEnvelopeAsync(resp, "insufficient_role");
                    Assert.That(err.GetProperty("details").GetProperty("requiredRole").GetString(), Is.EqualTo("Operator"));
                    Assert.That(err.GetProperty("details").GetProperty("actualRole").GetString(), Is.EqualTo("Viewer"));
                }

                // C3: GET /api/control/v2/backups/{fileName} and admin routes reject Operator with 403 insufficient_role.
                (HttpMethod Method, string Path)[] adminRoutes =
                [
                    (HttpMethod.Get, $"/api/control/v2/backups/{validBackup.FileName}"),
                    (HttpMethod.Post, "/api/control/v2/restart"),
                    (HttpMethod.Post, "/api/control/v2/update"),
                    (HttpMethod.Post, "/api/control/v2/restore"),
                ];
                foreach (var (method, path) in adminRoutes)
                {
                    using var resp = await client.SendAsync(MakeReq(method, path, opToken, method == HttpMethod.Post ? "{}" : null));
                    Assert.That((int)resp.StatusCode, Is.EqualTo(403), $"{method} {path} must reject Operator");
                    var err = await AssertErrorEnvelopeAsync(resp, "insufficient_role");
                    Assert.That(err.GetProperty("details").GetProperty("requiredRole").GetString(), Is.EqualTo("Administrator"));
                    Assert.That(err.GetProperty("details").GetProperty("actualRole").GetString(), Is.EqualTo("Operator"));
                }

                // Administrator can download valid backup zip and gets structured errors for bad/missing filenames.
                using (var dlResp = await client.SendAsync(MakeReq(HttpMethod.Get, $"/api/control/v2/backups/{validBackup.FileName}", adminToken)))
                {
                    Assert.That((int)dlResp.StatusCode, Is.EqualTo(200));
                    Assert.That(dlResp.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/zip"));
                }

                using (var badBak = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/backups/not-a-zip.sql", adminToken)))
                {
                    Assert.That((int)badBak.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(badBak, "invalid_backup_filename");
                }

                using (var missingBak = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/backups/missing-20261220.zip", adminToken)))
                {
                    Assert.That((int)missingBak.StatusCode, Is.EqualTo(404));
                    await AssertErrorEnvelopeAsync(missingBak, "backup_not_found");
                }

                // Domain error envelopes on GET endpoints.
                using (var badRealm = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/players?realm=invalid", viewerToken)))
                {
                    Assert.That((int)badRealm.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(badRealm, "invalid_realm");
                }

                using (var badLog = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/logs?file=../secret.log", opToken)))
                {
                    Assert.That((int)badLog.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(badLog, "invalid_log_file");
                }

                // GET /api/control/v2/update serves real Vietnamese notes from host-update.json.
                using (var updResp = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/update", viewerToken)))
                {
                    Assert.That((int)updResp.StatusCode, Is.EqualTo(200));
                    using var updDoc = JsonDocument.Parse(await updResp.Content.ReadAsStringAsync());
                    AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "update.schema.json")), updDoc.RootElement, "update.http");
                    Assert.That(updDoc.RootElement.GetProperty("notesEn").GetString(), Is.EqualTo("Faster startup."));
                    Assert.That(updDoc.RootElement.GetProperty("notesVi").GetString(), Is.EqualTo("Khởi động nhanh hơn."));
                }

                // Launcher-disabled envelopes on realm start/stop/restart, host restart, and operations GET.
                foreach (var path in new[] { "/api/control/v2/realms/s6/start", "/api/control/v2/realms/s6/stop", "/api/control/v2/realms/s6/restart" })
                {
                    using var resp = await client.SendAsync(MakeReq(HttpMethod.Post, path, opToken));
                    Assert.That((int)resp.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(resp, "launcher_disabled");
                }

                using (var opGetResp = await client.SendAsync(MakeReq(HttpMethod.Get, "/api/control/v2/operations/op-missing", viewerToken)))
                {
                    Assert.That((int)opGetResp.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(opGetResp, "launcher_disabled");
                }

                using (var unconfRestart = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/restart", adminToken, "{}")))
                {
                    Assert.That((int)unconfRestart.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(unconfRestart, "confirmation_required");
                }

                using (var confRestart = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/restart", adminToken, "{\"confirm\":true}")))
                {
                    Assert.That((int)confRestart.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(confRestart, "launcher_disabled");
                }

                // POST /api/control/v2/backups creates backup matching schema and leaves no .sql.tmp behind.
                string latestBackupFileName;
                using (var bakResp = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/backups", opToken)))
                {
                    Assert.That((int)bakResp.StatusCode, Is.EqualTo(200));
                    using var bakDoc = JsonDocument.Parse(await bakResp.Content.ReadAsStringAsync());
                    AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "backup-create.schema.json")), bakDoc.RootElement, "backup-create.http");
                    Assert.That(Directory.GetFiles(dir.FullName, "*.sql.tmp"), Is.Empty);
                    latestBackupFileName = bakDoc.RootElement.GetProperty("backup").GetProperty("fileName").GetString()!;
                }

                // POST /api/control/v2/host-window/maintenance & weekend-boost check status codes, reject invalid JSON, and log distinct messages.
                using (var badMaint = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/host-window/maintenance", opToken, "{not-json")))
                {
                    Assert.That((int)badMaint.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(badMaint, "invalid_json");
                }

                using (var maintResp = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/host-window/maintenance", opToken, "{\"enabled\":true}")))
                {
                    Assert.That((int)maintResp.StatusCode, Is.EqualTo(200));
                    using var maintDoc = JsonDocument.Parse(await maintResp.Content.ReadAsStringAsync());
                    AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "host-window.schema.json")), maintDoc.RootElement, "maintenance.http");
                    Assert.That(maintDoc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                    Assert.That(maintDoc.RootElement.GetProperty("realms").EnumerateArray().Select(r => r.GetString()), Is.EqualTo(new[] { "s6" }));
                    Assert.That(maintDoc.RootElement.GetProperty("errors").EnumerateArray().Select(e => e.GetString()), Has.Some.Contains("HTTP 500"));
                }

                HostRecentEvents.ClearForTests();
                using (var boostResp = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/host-window/weekend-boost", opToken, "{\"enabled\":true}")))
                {
                    Assert.That((int)boostResp.StatusCode, Is.EqualTo(200));
                    using var boostDoc = JsonDocument.Parse(await boostResp.Content.ReadAsStringAsync());
                    AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "host-window.schema.json")), boostDoc.RootElement, "weekend-boost.http");
                    var eventsJson = JsonSerializer.Serialize(HostRecentEvents.Snapshot(dir.FullName, 4));
                    Assert.That(eventsJson, Does.Contain("Weekend boost (2x EXP) enabled."));
                    Assert.That(eventsJson, Does.Not.Contain("Maintenance mode enabled."));
                }

                // restart-countdown strict validation + cancel
                foreach (var badBody in new[] { "{}", "{\"minutes\":15}", "{\"minutes\":\"5\"}", "{\"minutes\":0}" })
                {
                    using var badMin = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/host-window/restart-countdown", opToken, badBody));
                    Assert.That((int)badMin.StatusCode, Is.EqualTo(400), $"Body {badBody} must return 400 invalid_minutes");
                    await AssertErrorEnvelopeAsync(badMin, "invalid_minutes");
                }

                using (var validMin = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/host-window/restart-countdown", opToken, "{\"minutes\":5}")))
                {
                    Assert.That((int)validMin.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(validMin, "launcher_disabled");
                }

                using (var cancelResp = await client.SendAsync(MakeReq(HttpMethod.Post, "/api/control/v2/host-window/restart-countdown/cancel", opToken)))
                {
                    Assert.That((int)cancelResp.StatusCode, Is.EqualTo(200));
                    using var cancelDoc = JsonDocument.Parse(await cancelResp.Content.ReadAsStringAsync());
                    AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "host-window.schema.json")), cancelDoc.RootElement, "restart-countdown-cancel.http");
                }

                // POST /api/control/v2/restore rejects fixed word RESTORE and fileName, accepts machine name, and never leaks raw ex.Message.
                using (var restoreWord = await client.SendAsync(MakeReq(
                    HttpMethod.Post,
                    "/api/control/v2/restore",
                    adminToken,
                    JsonSerializer.Serialize(new { fileName = validBackup.FileName, confirmText = "RESTORE" }))))
                {
                    Assert.That((int)restoreWord.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(restoreWord, "confirmation_required");
                }

                using (var restoreName = await client.SendAsync(MakeReq(
                    HttpMethod.Post,
                    "/api/control/v2/restore",
                    adminToken,
                    JsonSerializer.Serialize(new { fileName = validBackup.FileName, confirmText = validBackup.FileName }))))
                {
                    Assert.That((int)restoreName.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(restoreName, "confirmation_required");
                }

                // Write corrupt zip after POST /api/control/v2/backups so retention does not prune it before the restore test.
                File.WriteAllText(Path.Combine(backupsDir, "corrupt-20261220.zip"), "not-a-valid-zip-file");
                using (var corruptRestore = await client.SendAsync(MakeReq(
                    HttpMethod.Post,
                    "/api/control/v2/restore",
                    adminToken,
                    JsonSerializer.Serialize(new { fileName = "corrupt-20261220.zip", confirmText = Environment.MachineName }))))
                {
                    Assert.That((int)corruptRestore.StatusCode, Is.EqualTo(500));
                    var err = await AssertErrorEnvelopeAsync(corruptRestore, "restore_failed");
                    Assert.That(err.GetProperty("message").GetString(), Is.EqualTo("Backup restore failed."));
                    Assert.That(err.GetProperty("message").GetString(), Does.Not.Contain("End of Central Directory"));
                }

                using (var restoreOk = await client.SendAsync(MakeReq(
                    HttpMethod.Post,
                    "/api/control/v2/restore",
                    adminToken,
                    JsonSerializer.Serialize(new { fileName = latestBackupFileName, confirmText = Environment.MachineName }))))
                {
                    Assert.That((int)restoreOk.StatusCode, Is.EqualTo(200));
                    using var restoreDoc = JsonDocument.Parse(await restoreOk.Content.ReadAsStringAsync());
                    AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "restore.schema.json")), restoreDoc.RootElement, "restore.http");
                }
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            HostRecentEvents.ClearForTests();
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies pairing redeem keys rate limiting on <see cref="ControlAccessPolicy.RawRemoteIpItemKey"/>, enforces the global cap, and caps bodies at 4 KB.</summary>
    [Test]
    public async Task PairingRedeem_UsesRawRemoteIpEnforcesGlobalCapAndBodyLimitAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-pair-rl-");
        try
        {
            var settingsPath = Path.Combine(dir.FullName, "hnmo-settings.json");
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(new HostSettings { TrustedControlProxies = ["100.64.0.55/32"] }));
            var options = new LauncherOptions
            {
                HostSetupToken = "test-pair-token",
                SettingsFilePath = settingsPath,
                SavePath = ".",
                WebPort = 8080,
                AdminUrl = "http://127.0.0.1:18095",
            };

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            app.Use((ctx, next) =>
            {
                if (ctx.Request.Headers.TryGetValue("X-Test-Raw-Ip", out var raw) && IPAddress.TryParse(raw.ToString(), out var rawIp))
                {
                    ctx.Items[ControlAccessPolicy.RawRemoteIpItemKey] = rawIp;
                }

                if (ctx.Request.Headers.TryGetValue("X-Test-Rewritten-Ip", out var rewritten) && IPAddress.TryParse(rewritten.ToString(), out var rewrittenIp))
                {
                    ctx.Connection.RemoteIpAddress = rewrittenIp;
                }

                return next();
            });
            using var http = new HttpClient();
            ControlEndpoints.Map(app, launcher: null, maintenance: null, options, dir.FullName, dir.FullName, http, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };

                HttpRequestMessage MakeRedeem(string rawIp, string rewrittenIp, string body)
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, "/api/control/pairing/redeem")
                    {
                        Content = new StringContent(body, Encoding.UTF8, "application/json"),
                    };
                    req.Headers.TryAddWithoutValidation("X-Test-Raw-Ip", rawIp);
                    req.Headers.TryAddWithoutValidation("X-Test-Rewritten-Ip", rewrittenIp);
                    req.Headers.TryAddWithoutValidation("X-Forwarded-For", rewrittenIp);
                    return req;
                }

                // 1. Oversized body (> 4 KB) returns 413 JSON envelope.
                var oversized = "{\"code\":\"AAAA-BBBB\",\"name\":\"" + new string('x', 4100) + "\"}";
                using (var resp = await client.SendAsync(MakeRedeem("100.64.0.55", "100.64.0.10", oversized)))
                {
                    Assert.That((int)resp.StatusCode, Is.EqualTo(413));
                    await AssertErrorEnvelopeAsync(resp, "payload_too_large");
                }

                // 2. Spoofed X-Forwarded-For / rewritten RemoteIpAddress cannot bypass per-peer limit keyed on RawRemoteIpItemKey.
                for (var i = 1; i <= PairedDeviceStore.MaxRedeemAttemptsPerWindow; i++)
                {
                    using var resp = await client.SendAsync(MakeRedeem("100.64.0.55", $"10.0.0.{i}", "{\"code\":\"BAD0-CODE\",\"name\":\"Probe\"}"));
                    Assert.That((int)resp.StatusCode, Is.EqualTo(401), $"Attempt {i} from same RawRemoteIp should be 401 invalid_pairing_code");
                }

                // Per-IP rejections must not consume global quota slots.
                for (var extra = 0; extra < 5; extra++)
                {
                    using var limitedResp = await client.SendAsync(MakeRedeem("100.64.0.55", $"10.0.0.{90 + extra}", "{\"code\":\"BAD0-CODE\",\"name\":\"Probe\"}"));
                    Assert.That((int)limitedResp.StatusCode, Is.EqualTo(429));
                    await AssertErrorEnvelopeAsync(limitedResp, "rate_limited");
                }

                // 3. Global cap (20/min) triggers across distinct RawRemoteIp peers (only 10 consumed above).
                File.WriteAllText(
                    settingsPath,
                    JsonSerializer.Serialize(new HostSettings { TrustedControlProxies = ["100.64.0.0/10"] }));
                var consumed = PairedDeviceStore.MaxRedeemAttemptsPerWindow;
                var peerIdx = 60;
                while (consumed < 20)
                {
                    using var resp = await client.SendAsync(MakeRedeem($"100.64.0.{peerIdx++}", "10.0.1.1", "{\"code\":\"BAD0-CODE\",\"name\":\"Probe\"}"));
                    Assert.That((int)resp.StatusCode, Is.EqualTo(401), $"Global attempt {consumed + 1} should still be under cap");
                    consumed++;
                }

                using (var globalCapResp = await client.SendAsync(MakeRedeem("100.64.0.200", "10.0.2.1", "{\"code\":\"BAD0-CODE\",\"name\":\"Probe\"}")))
                {
                    Assert.That((int)globalCapResp.StatusCode, Is.EqualTo(429));
                    await AssertErrorEnvelopeAsync(globalCapResp, "rate_limited");
                }
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            // HostUpdateService started by ControlEndpoints.Map may still be finishing its initial write.
            for (var attempt = 0; attempt < 20 && dir.Exists; attempt++)
            {
                try
                {
                    dir.Delete(recursive: true);
                    break;
                }
                catch (IOException) when (attempt < 19)
                {
                    await Task.Delay(50);
                }
                catch (UnauthorizedAccessException) when (attempt < 19)
                {
                    await Task.Delay(50);
                }
            }
        }
    }

    /// <summary>Verifies A2 private-network <c>adminUrl</c>, <c>websiteAdminPath</c>, and <c>hostWindow</c> on <c>GET /api/control/v2/status</c>.</summary>
    [Test]
    public async Task Status_ResolvesPrivateAdminUrlWebsiteAdminPathAndHostWindowAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-a2-");
        try
        {
            var options = new LauncherOptions
            {
                HostSetupToken = "test-a2-token",
                WebPort = 8080,
                SeasonSixEnabled = true,
                AdminUrl = "http://127.0.0.1:18095",
            };

            // Direct helper checks: configured PublicAddress and detected Tailscale IP win over spoofed request Host.
            var tsHostCtx = new DefaultHttpContext();
            tsHostCtx.Request.Scheme = "http";
            tsHostCtx.Request.Host = new HostString("evil.ts.net", 8080);
            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(tsHostCtx, new HostSettings { PublicAddress = "localhost" }, options, null, "/my-admin", () => "100.64.10.20", () => []),
                Is.EqualTo("http://100.64.10.20:8080/my-admin/"));
            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(tsHostCtx, new HostSettings { PublicAddress = "play.example.com" }, options, null, "/my-admin", () => "100.64.10.20", () => []),
                Is.EqualTo("http://play.example.com:8080/my-admin/"));
            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(tsHostCtx, new HostSettings { PublicAddress = "localhost" }, options, null, "/my-admin", () => null, () => []),
                Is.EqualTo(options.PrimaryAdminUrl));

            // Malformed Host must not throw UriFormatException or leak websiteAdminPath.
            var malformedCtx = new DefaultHttpContext();
            malformedCtx.Request.Scheme = "http";
            malformedCtx.Request.Host = new HostString("[bad:::/x");
            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(malformedCtx, new HostSettings { PublicAddress = "localhost" }, options, null, "/secret-admin", () => null, () => []),
                Is.EqualTo(options.PrimaryAdminUrl));

            // Verified local interface IP matching request Host is mirrored safely.
            var verifiedNicCtx = new DefaultHttpContext();
            verifiedNicCtx.Request.Scheme = "http";
            verifiedNicCtx.Request.Host = new HostString("192.168.10.5", 8080);
            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(verifiedNicCtx, new HostSettings { PublicAddress = "localhost" }, options, null, "/my-admin", () => null, () => [IPAddress.Parse("192.168.10.5")]),
                Is.EqualTo("http://192.168.10.5:8080/my-admin/"));

            var localCtx = new DefaultHttpContext();
            localCtx.Request.Scheme = "http";
            localCtx.Request.Host = new HostString("127.0.0.1", 8080);
            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(localCtx, new HostSettings { PublicAddress = "localhost" }, options, null, "my-admin", () => "100.64.10.20", () => []),
                Is.EqualTo("http://100.64.10.20:8080/my-admin/"));

            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(localCtx, new HostSettings { PublicAddress = "play.example.com" }, options, null, "/my-admin/", () => null, () => []),
                Is.EqualTo("http://play.example.com:8080/my-admin/"));

            Assert.That(
                ControlV2Endpoints.ResolvePrivateAdminUrl(localCtx, new HostSettings { PublicAddress = "https://play.example.com" }, options, null, "my-admin", () => null, () => []),
                Is.EqualTo("https://play.example.com/my-admin/"));

            // End-to-end GET /api/control/v2/status with snapshot flags + active countdown + Tailscale IP.
            using var http = new HttpClient(new StubHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/internal/host-window/snapshot")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"onlineCount\":7,\"maintenanceMode\":true,\"weekendBoost\":true}", Encoding.UTF8, "application/json"),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
            }));

            HostRestartCountdown.Start(10, (_, _) => Task.CompletedTask, _ => Task.CompletedTask);
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            var updater = new HnmoUpdater(dir.FullName, dir.FullName, 8080, 18095, app.Services.GetRequiredService<IHttpClientFactory>(), NullLogger.Instance);
            var devices = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            ControlV2Endpoints.Map(
                app,
                launcher: null,
                options,
                dir.FullName,
                dir.FullName,
                http,
                updater,
                readiness: null,
                devices,
                () => null,
                NullLogger.Instance,
                getWebsiteAdminPath: _ => Task.FromResult<string?>("/my-admin"),
                detectTailscaleIp: () => "100.64.10.20");
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, options.HostSetupToken);

                using var resp = await client.GetAsync("/api/control/v2/status");
                Assert.That((int)resp.StatusCode, Is.EqualTo(200));
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                AssertMatchesSchema(ReadJson(Path.Combine(FindContractsDir(), "status.schema.json")), doc.RootElement, "status.a2.http");
                Assert.That(doc.RootElement.GetProperty("adminUrl").GetString(), Is.EqualTo("http://100.64.10.20:8080/my-admin/"));
                Assert.That(doc.RootElement.GetProperty("websiteAdminPath").GetString(), Is.EqualTo("my-admin"));
                var hw = doc.RootElement.GetProperty("hostWindow");
                Assert.That(hw.GetProperty("maintenance").GetBoolean(), Is.True);
                Assert.That(hw.GetProperty("weekendBoost").GetBoolean(), Is.True);
                var sr = hw.GetProperty("scheduledRestart");
                Assert.That(sr.GetProperty("active").GetBoolean(), Is.True);
                Assert.That(sr.GetProperty("minutes").GetInt32(), Is.EqualTo(10));
            }
            finally
            {
                HostRestartCountdown.Cancel();
                await app.StopAsync();
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies unified v2 error envelopes on <c>POST /api/control/pairing/redeem</c> and A5 peer allowlist HTTP enforcement.</summary>
    [Test]
    public async Task PairingRedeem_UsesUnifiedV2ErrorEnvelopeAndManagementPeerGateAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-redeem-env-");
        try
        {
            var settingsPath = Path.Combine(dir.FullName, HostSettingsStore.FileName);
            File.WriteAllText(
                settingsPath,
                JsonSerializer.Serialize(new HostSettings { ManagementAllowedPeers = ["100.64.0.10/32"] }));

            var options = new LauncherOptions
            {
                HostSetupToken = "test-redeem-env-token",
                SavePath = dir.FullName,
                SettingsFilePath = settingsPath,
                WebPort = 8080,
                DatabasePort = 1,
                AdminUrl = "http://127.0.0.1:18095",
            };

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            app.Use((ctx, next) =>
            {
                if (ctx.Request.Headers.TryGetValue("X-Test-Raw-Ip", out var raw) && IPAddress.TryParse(raw.ToString(), out var rawIp))
                {
                    ctx.Items[ControlAccessPolicy.RawRemoteIpItemKey] = rawIp;
                    ctx.Connection.RemoteIpAddress = rawIp;
                }

                return next();
            });
            using var http = new HttpClient();
            ControlEndpoints.Map(app, launcher: null, maintenance: null, options, dir.FullName, dir.FullName, http, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };

                // 1. invalid_name -> 400 v2 envelope.
                using (var resp = await client.PostAsync(
                    "/api/control/pairing/redeem",
                    new StringContent("{\"code\":\"AAAA-BBBB\",\"name\":\"   \"}", Encoding.UTF8, "application/json")))
                {
                    Assert.That((int)resp.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(resp, "invalid_name");
                }

                // 2. invalid_pairing_code -> 401 v2 envelope.
                using (var resp = await client.PostAsync(
                    "/api/control/pairing/redeem",
                    new StringContent("{\"code\":\"ZZZZ-YYYY\",\"name\":\"OwnerPhone\"}", Encoding.UTF8, "application/json")))
                {
                    Assert.That((int)resp.StatusCode, Is.EqualTo(401));
                    await AssertErrorEnvelopeAsync(resp, "invalid_pairing_code");
                }

                // 3. pairing_expired -> 401 v2 envelope (short 1-second TTL).
                string shortCode;
                using (var startReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/pairing/start")
                {
                    Content = new StringContent("{\"role\":\"Viewer\",\"ttlSeconds\":1}", Encoding.UTF8, "application/json"),
                })
                {
                    startReq.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var startResp = await client.SendAsync(startReq);
                    Assert.That((int)startResp.StatusCode, Is.EqualTo(200));
                    using var startDoc = JsonDocument.Parse(await startResp.Content.ReadAsStringAsync());
                    shortCode = startDoc.RootElement.GetProperty("code").GetString()!;
                }

                await Task.Delay(1150);
                using (var expiredResp = await client.PostAsync(
                    "/api/control/pairing/redeem",
                    new StringContent(JsonSerializer.Serialize(new { code = shortCode, name = "LateDevice" }), Encoding.UTF8, "application/json")))
                {
                    Assert.That((int)expiredResp.StatusCode, Is.EqualTo(401));
                    await AssertErrorEnvelopeAsync(expiredResp, "pairing_expired");
                }

                // 4. A5: non-allowlisted 100.64.x.x shared-network player rejected 403 forbidden_peer on BOTH redeem and v2.
                using (var blockedRedeem = new HttpRequestMessage(HttpMethod.Post, "/api/control/pairing/redeem")
                {
                    Content = new StringContent("{\"code\":\"AAAA-BBBB\",\"name\":\"Player\"}", Encoding.UTF8, "application/json"),
                })
                {
                    blockedRedeem.Headers.TryAddWithoutValidation("X-Test-Raw-Ip", "100.64.0.77");
                    using var resp = await client.SendAsync(blockedRedeem);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(403));
                    await AssertErrorEnvelopeAsync(resp, "forbidden_peer");
                }

                using (var blockedV2 = new HttpRequestMessage(HttpMethod.Get, "/api/control/v2/status"))
                {
                    blockedV2.Headers.TryAddWithoutValidation("X-Test-Raw-Ip", "100.64.0.77");
                    using var resp = await client.SendAsync(blockedV2);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(403));
                    await AssertErrorEnvelopeAsync(resp, "forbidden_peer");
                }

                // 5. Allowlisted owner peer (100.64.0.10) can redeem and call v2 status.
                string ownerCode;
                using (var startReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/pairing/start")
                {
                    Content = new StringContent("{\"role\":\"Viewer\"}", Encoding.UTF8, "application/json"),
                })
                {
                    startReq.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var startResp = await client.SendAsync(startReq);
                    using var startDoc = JsonDocument.Parse(await startResp.Content.ReadAsStringAsync());
                    ownerCode = startDoc.RootElement.GetProperty("code").GetString()!;
                }

                string ownerToken;
                using (var allowRedeem = new HttpRequestMessage(HttpMethod.Post, "/api/control/pairing/redeem")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { code = ownerCode, name = "OwnerTablet" }), Encoding.UTF8, "application/json"),
                })
                {
                    allowRedeem.Headers.TryAddWithoutValidation("X-Test-Raw-Ip", "100.64.0.10");
                    using var resp = await client.SendAsync(allowRedeem);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(200));
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                    ownerToken = doc.RootElement.GetProperty("token").GetString()!;
                }

                using (var allowV2 = new HttpRequestMessage(HttpMethod.Get, "/api/control/v2/status"))
                {
                    allowV2.Headers.TryAddWithoutValidation("X-Test-Raw-Ip", "100.64.0.10");
                    allowV2.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ownerToken);
                    using var resp = await client.SendAsync(allowV2);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(200));
                }
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            for (var attempt = 0; attempt < 20 && dir.Exists; attempt++)
            {
                try
                {
                    dir.Delete(recursive: true);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 19)
                {
                    await Task.Delay(50);
                }
            }
        }
    }

    /// <summary>
    /// A host with the shared program: Season 6.3's own port, the shared program's state and its crashes apart from the realms' ones;
    /// the Arena is on with one other season.
    /// </summary>
    [Test]
    public async Task SharedHost_StatusTellsTheSharedProgramFromTheRealmsAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-shared-");
        using var adminPanel = new TcpListener(IPAddress.Loopback, 0);
        adminPanel.Start();
        try
        {
            var adminPort = ((IPEndPoint)adminPanel.LocalEndpoint).Port;
            var options = new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", SavePath = dir.FullName };
            var settings = new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = adminPort,
                ConnectServerPort = 1,
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = true,
                ClassicEnabled = false,
            };
            var now = DateTimeOffset.UtcNow;
            CrashIncident Crash(string text, bool restarted = true, double hoursAgo = 1)
                => new() { SummaryEn = text, AutoRestarted = restarted, OccurredAtUtc = now.AddHours(-hoursAgo) };
            CrashIncident[] incidents =
            [
                Crash("Shared Host crashed"),
                Crash("[Season 6.3] crashed"),
                Crash("[Season 6.3] crashed"),
                Crash("[Season 6.3] crashed", hoursAgo: 30),
                Crash("[Arena] crashed", restarted: false),
            ];

            var realms = ControlV2Endpoints.BuildFourRealmStatuses(options, settings, launcher: null, readiness: null, new Dictionary<string, int>(), dir.FullName, incidents);
            Assert.That(realms.Where(r => r.Enabled).Select(r => r.Realm), Is.EqualTo(new[] { "s6", "arena" }));
            Assert.That(realms[0].AdminPort, Is.EqualTo(adminPort + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: true)));
            Assert.That(realms.Select(r => r.CrashRestarts24h), Is.EqualTo(new[] { 2, 0, 0, 0 }));

            var shared = await ControlV2Endpoints.BuildSharedHostStatusAsync(options, settings, launcher: null, dir.FullName, realms, incidents, CancellationToken.None);
            Assert.That(shared, Is.EqualTo(new ControlV2SharedHostStatus(false, "stopped", true, false, adminPort, null, 1)));

            // The older way: no shared program, and the crashes without a name are Season 6.3's.
            settings.StandaloneSharedHostMode = false;
            Assert.That(await ControlV2Endpoints.BuildSharedHostStatusAsync(options, settings, launcher: null, dir.FullName, realms, incidents, CancellationToken.None), Is.Null);
            realms = ControlV2Endpoints.BuildFourRealmStatuses(options, settings, launcher: null, readiness: null, new Dictionary<string, int>(), dir.FullName, incidents);
            Assert.That(realms[0].AdminPort, Is.EqualTo(adminPort));
            Assert.That(realms[0].CrashRestarts24h, Is.EqualTo(1));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>With an own database of Season 6.3 a backup of the shared one alone has no Season 6.3 characters.</summary>
    [Test]
    public void BackupRealms_FollowTheDatabaseOfSeasonSix()
    {
        Assert.That(ControlV2Endpoints.MapDatabasesToRealms(["hnmo", "hnmo_s9"], separateSeasonSix: true), Is.EqualTo(new[] { "s9" }));
        Assert.That(ControlV2Endpoints.MapDatabasesToRealms(["hnmo", "hnmo_s6"], separateSeasonSix: true), Is.EqualTo(new[] { "s6" }));
        Assert.That(ControlV2Endpoints.MapDatabasesToRealms(["hnmo", "hnmo_s6"]), Is.EqualTo(new[] { "s6" }));
        Assert.That(ControlV2Endpoints.MapDatabasesToRealms(["hnmo", "hnmo_classic"], separateSeasonSix: false), Is.EqualTo(new[] { "s6", "classic" }));
    }

    /// <summary>Verifies security review hardening for backup/restore coordination, error sanitization, live ports, logs realm scoping, and pairing/device envelopes.</summary>
    [Test]
    public async Task SecurityReviewFixes_BackupGatesSanitizationLivePortsLogsAndPairingEnvelopesAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-secfixes-");
        try
        {
            // 1. Live AdminPort + port clamping (#10, #11).
            var options = new LauncherOptions
            {
                HostSetupToken = "test-secfix-token",
                SavePath = dir.FullName,
                SettingsFilePath = Path.Combine(dir.FullName, HostSettingsStore.FileName),
                WebPort = 8080,
                DatabasePort = 1,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
                AdminUrl = "http://127.0.0.1:18095",
            };
            var liveTargets = ControlV2Endpoints.ResolveAdminTargetsByRealm(
                options,
                new HostSettings { AdminPort = 19000, SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true },
                launcher: null,
                dir.FullName);
            Assert.That(liveTargets.Select(t => t.BaseUrl), Is.EqualTo(new[]
            {
                "http://127.0.0.1:19000",
                "http://127.0.0.1:19001",
                "http://127.0.0.1:19002",
                "http://127.0.0.1:19003",
            }));
            var clampedRealms = ControlV2Endpoints.BuildFourRealmStatuses(
                options,
                new HostSettings { ConnectServerPort = 65535, AdminPort = 65535 },
                launcher: null,
                readiness: null,
                new Dictionary<string, int>(),
                dir.FullName,
                []);
            Assert.That(clampedRealms.All(r => r.ConnectServerPort is >= 1 and <= 65535 && r.AdminPort is >= 1 and <= 65535), Is.True);

            // 2. Sanitized unexpected operation failure never leaks raw ex.Message (#4).
            var rawOp = new ControlOperationResult(
                "op-err-1",
                "restart",
                "s6",
                "failed",
                false,
                "secret-stack-trace",
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                HttpStatusCode: 500,
                MessageKey: "operationFailed",
                MessageEn: "secret-stack-trace",
                MessageVi: "secret-stack-trace");
            var sanitizedOp = ControlV2Endpoints.BuildOperationResponse(rawOp);
            Assert.That(sanitizedOp.Error, Is.EqualTo("operationFailed"));
            Assert.That(sanitizedOp.MessageEn, Is.EqualTo("The operation could not be completed."));
            Assert.That(sanitizedOp.MessageVi, Is.EqualTo("Không thể hoàn tất thao tác."));
            Assert.That(sanitizedOp.Message, Does.Not.Contain("secret-stack-trace"));

            // 3. Backup/restore coordination lease (#2).
            var bak1 = ControlOperations.CreateBackupZip(dir.FullName);
            Assert.That(ControlOperations.TryBeginBackup(out var bakLease), Is.True);
            try
            {
                Assert.That(ControlOperations.IsBackupInProgress, Is.True);
                Assert.That(ControlOperations.TryBeginBackup(out _), Is.False);
                Assert.That(ControlOperations.TryBeginRestore(out _), Is.False);

                // Updater.Start refuses to start while a backup lease is held (#2).
                var updateDir = Path.Combine(dir.FullName, "upd-check");
                Directory.CreateDirectory(updateDir);
                File.WriteAllText(Path.Combine(updateDir, "manifest.json"), "{\"version\":\"1.0.0\",\"files\":[]}");
                var services = new ServiceCollection().AddHttpClient().BuildServiceProvider();
                var gateUpdater = new HnmoUpdater(updateDir, dir.FullName, 8080, 18095, services.GetRequiredService<IHttpClientFactory>(), NullLogger.Instance);
                var (updOk, updMsg) = gateUpdater.Start(() => Task.CompletedTask);
                Assert.That(updOk, Is.False);
                Assert.That(updMsg, Does.Contain("backup"));
            }
            finally
            {
                bakLease.Dispose();
            }

            Assert.That(ControlOperations.IsBackupInProgress, Is.False);

            // 4. End-to-end HTTP checks: backup/restore 409 contention, cross-realm log file rejection (#13),
            //    and pairing/devices v2 error envelopes + non-object/wrong-type JSON (#6).
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            using var http = new HttpClient();
            ControlEndpoints.Map(app, launcher: null, maintenance: null, options, dir.FullName, dir.FullName, http, NullLogger.Instance);
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };

                // Unauthenticated pairing/start, devices, and revoke emit v2 401 unauthorized envelopes (never empty 403).
                foreach (var (method, path) in new[]
                {
                    (HttpMethod.Post, "/api/control/pairing/start"),
                    (HttpMethod.Get, "/api/control/devices"),
                    (HttpMethod.Post, "/api/control/devices/dev-missing/revoke"),
                })
                {
                    using var req = new HttpRequestMessage(method, path);
                    using var resp = await client.SendAsync(req);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(401), $"{method} {path} must return 401 envelope");
                    await AssertErrorEnvelopeAsync(resp, "unauthorized");
                }

                // Valid non-object / wrong-type JSON in pairing/start returns 400 invalid_json (never 500).
                foreach (var badBody in new[] { "[]", "\"x\"", "null", "{\"ttlSeconds\":\"abc\"}", "{\"role\":123}" })
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, "/api/control/pairing/start")
                    {
                        Content = new StringContent(badBody, Encoding.UTF8, "application/json"),
                    };
                    req.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var resp = await client.SendAsync(req);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(400), $"pairing/start body {badBody} must return 400");
                    await AssertErrorEnvelopeAsync(resp, "invalid_json");
                }

                using (var badRole = new HttpRequestMessage(HttpMethod.Post, "/api/control/pairing/start")
                {
                    Content = new StringContent("{\"role\":\"SuperAdmin\"}", Encoding.UTF8, "application/json"),
                })
                {
                    badRole.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var resp = await client.SendAsync(badRole);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(resp, "invalid_role");
                }

                using (var missingDev = new HttpRequestMessage(HttpMethod.Post, "/api/control/devices/dev-missing/revoke"))
                {
                    missingDev.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var resp = await client.SendAsync(missingDev);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(404));
                    await AssertErrorEnvelopeAsync(resp, "device_not_found");
                }

                // Cross-realm log file request returns 400 invalid_log_file (#13).
                using (var crossLog = new HttpRequestMessage(HttpMethod.Get, "/api/control/v2/logs?realm=s6&file=server-s9.log"))
                {
                    crossLog.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var resp = await client.SendAsync(crossLog);
                    Assert.That((int)resp.StatusCode, Is.EqualTo(400));
                    await AssertErrorEnvelopeAsync(resp, "invalid_log_file");
                }

                // Active backup lease blocks POST /api/control/v2/backups and POST /api/control/v2/restore with 409 backup_in_progress.
                Assert.That(ControlOperations.TryBeginBackup(out var heldLease), Is.True);
                try
                {
                    using var bakBusyReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/v2/backups");
                    bakBusyReq.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var bakBusyResp = await client.SendAsync(bakBusyReq);
                    Assert.That((int)bakBusyResp.StatusCode, Is.EqualTo(409));
                    await AssertErrorEnvelopeAsync(bakBusyResp, "backup_in_progress");

                    using var resBusyReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/v2/restore")
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { fileName = bak1.FileName, confirmText = Environment.MachineName }), Encoding.UTF8, "application/json"),
                    };
                    resBusyReq.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var resBusyResp = await client.SendAsync(resBusyReq);
                    Assert.That((int)resBusyResp.StatusCode, Is.EqualTo(409));
                    await AssertErrorEnvelopeAsync(resBusyResp, "backup_in_progress");
                }
                finally
                {
                    heldLease.Dispose();
                }

                // Confirmation error details advertise acceptsPublicAddress (#14).
                using (var confErrReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/v2/emergency-lock")
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                })
                {
                    confErrReq.Headers.Add(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var confErrResp = await client.SendAsync(confErrReq);
                    Assert.That((int)confErrResp.StatusCode, Is.EqualTo(400));
                    var err = await AssertErrorEnvelopeAsync(confErrResp, "confirmation_required");
                    Assert.That(err.GetProperty("details").GetProperty("acceptsPublicAddress").GetBoolean(), Is.True);
                    Assert.That(err.GetProperty("message").GetString(), Does.Contain("PublicAddress"));
                }
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            for (var attempt = 0; attempt < 20 && dir.Exists; attempt++)
            {
                try
                {
                    dir.Delete(recursive: true);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 19)
                {
                    await Task.Delay(50);
                }
            }
        }
    }

    private static async Task<JsonElement> AssertErrorEnvelopeAsync(HttpResponseMessage response, string expectedCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.That(raw, Is.Not.Empty, $"Expected JSON error envelope for '{expectedCode}', got empty body");
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement.Clone();
        var errorSchema = ReadJson(Path.Combine(FindContractsDir(), "error.schema.json"));
        AssertMatchesSchema(errorSchema, root, $"error.{expectedCode}");
        Assert.That(root.GetProperty("error").GetString(), Is.EqualTo(expectedCode));
        Assert.That(root.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(root.GetProperty("message").GetString(), Is.Not.Null.And.Not.Empty);
        Assert.That(root.GetProperty("messageVi").GetString(), Is.Not.Null.And.Not.Empty);
        return root;
    }

    private static string FindContractsDir()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "contracts", "control-v2");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate contracts/control-v2 directory.");
    }

    private static JsonElement ReadJson(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    private static void AssertMatchesSchema(JsonElement schema, JsonElement payload, string label)
    {
        var errors = ValidateSchema(schema, payload, "$", schema);
        Assert.That(errors, Is.Empty, $"{label} failed JSON Schema validation:\n{string.Join("\n", errors)}");
    }

    private static List<string> ValidateSchema(JsonElement schema, JsonElement value, string path, JsonElement? rootSchema = null)
    {
        var effectiveRoot = rootSchema ?? schema;
        var errors = new List<string>();

        if (schema.TryGetProperty("$ref", out var refProp) && refProp.ValueKind == JsonValueKind.String)
        {
            var refStr = refProp.GetString() ?? string.Empty;
            if (refStr.StartsWith("#/$defs/", StringComparison.Ordinal)
                && effectiveRoot.TryGetProperty("$defs", out var defs)
                && defs.TryGetProperty(refStr["#/$defs/".Length..], out var resolved))
            {
                return ValidateSchema(resolved, value, path, effectiveRoot);
            }
        }

        if (schema.TryGetProperty("oneOf", out var oneOfProp) && oneOfProp.ValueKind == JsonValueKind.Array)
        {
            var matches = 0;
            foreach (var branch in oneOfProp.EnumerateArray())
            {
                if (ValidateSchema(branch, value, path, effectiveRoot).Count == 0)
                {
                    matches++;
                }
            }

            if (matches != 1)
            {
                errors.Add($"{path}: expected exactly 1 oneOf branch match, got {matches}");
            }

            return errors;
        }

        if (schema.TryGetProperty("const", out var constVal) && !JsonValuesEqual(constVal, value))
        {
            errors.Add($"{path}: expected const {constVal.GetRawText()}, got {value.GetRawText()}");
        }

        if (schema.TryGetProperty("enum", out var enumProp) && enumProp.ValueKind == JsonValueKind.Array)
        {
            var matched = enumProp.EnumerateArray().Any(item => JsonValuesEqual(item, value));
            if (!matched)
            {
                errors.Add($"{path}: value {value.GetRawText()} is not in enum {enumProp.GetRawText()}");
            }
        }

        if (schema.TryGetProperty("type", out var typeProp))
        {
            if (typeProp.ValueKind == JsonValueKind.String)
            {
                var expectedType = typeProp.GetString()!;
                if (!MatchesJsonType(expectedType, value))
                {
                    errors.Add($"{path}: expected type '{expectedType}', got {value.ValueKind}");
                    return errors;
                }
            }
            else if (typeProp.ValueKind == JsonValueKind.Array)
            {
                var allowed = typeProp.EnumerateArray().Select(t => t.GetString()!).ToArray();
                if (!allowed.Any(t => MatchesJsonType(t, value)))
                {
                    errors.Add($"{path}: expected type in [{string.Join(", ", allowed)}], got {value.ValueKind}");
                    return errors;
                }
            }
        }

        if (value.ValueKind == JsonValueKind.String && schema.TryGetProperty("format", out var formatProp))
        {
            var format = formatProp.GetString();
            var str = value.GetString() ?? string.Empty;
            if (string.Equals(format, "date-time", StringComparison.Ordinal)
                && (!str.Contains('T', StringComparison.Ordinal)
                    || !DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)))
            {
                errors.Add($"{path}: value '{str}' is not a valid RFC 3339 date-time");
            }
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            var numeric = value.GetDouble();
            if (schema.TryGetProperty("minimum", out var minProp) && numeric < minProp.GetDouble())
            {
                errors.Add($"{path}: value {numeric} is less than minimum {minProp.GetDouble()}");
            }

            if (schema.TryGetProperty("maximum", out var maxProp) && numeric > maxProp.GetDouble())
            {
                errors.Add($"{path}: value {numeric} exceeds maximum {maxProp.GetDouble()}");
            }
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            var count = value.GetArrayLength();
            if (schema.TryGetProperty("minItems", out var minItemsProp) && count < minItemsProp.GetInt32())
            {
                errors.Add($"{path}: array length {count} is less than minItems {minItemsProp.GetInt32()}");
            }

            if (schema.TryGetProperty("maxItems", out var maxItemsProp) && count > maxItemsProp.GetInt32())
            {
                errors.Add($"{path}: array length {count} exceeds maxItems {maxItemsProp.GetInt32()}");
            }

            if (schema.TryGetProperty("items", out var itemsSchema) && itemsSchema.ValueKind == JsonValueKind.Object)
            {
                var idx = 0;
                foreach (var item in value.EnumerateArray())
                {
                    errors.AddRange(ValidateSchema(itemsSchema, item, $"{path}[{idx}]", effectiveRoot));
                    idx++;
                }
            }
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var reqProp) && reqProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var req in reqProp.EnumerateArray())
                {
                    var name = req.GetString()!;
                    if (!value.TryGetProperty(name, out _))
                    {
                        errors.Add($"{path}: missing required property '{name}'");
                    }
                }
            }

            var hasProps = schema.TryGetProperty("properties", out var propsSchema) && propsSchema.ValueKind == JsonValueKind.Object;
            var hasAdditional = schema.TryGetProperty("additionalProperties", out var additionalProp);
            foreach (var prop in value.EnumerateObject())
            {
                if (hasProps && propsSchema.TryGetProperty(prop.Name, out var propSchema))
                {
                    errors.AddRange(ValidateSchema(propSchema, prop.Value, $"{path}.{prop.Name}", effectiveRoot));
                }
                else if (hasAdditional && additionalProp.ValueKind == JsonValueKind.False)
                {
                    errors.Add($"{path}.{prop.Name}: additional property is not allowed");
                }
                else if (hasAdditional && additionalProp.ValueKind == JsonValueKind.Object)
                {
                    errors.AddRange(ValidateSchema(additionalProp, prop.Value, $"{path}.{prop.Name}", effectiveRoot));
                }
            }
        }

        return errors;
    }

    private static bool MatchesJsonType(string expectedType, JsonElement value) => expectedType switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && (value.TryGetInt64(out _) || (!value.GetRawText().Contains('.', StringComparison.Ordinal) && !value.GetRawText().Contains('e', StringComparison.OrdinalIgnoreCase))),
        _ => false,
    };

    private static bool JsonValuesEqual(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind)
        {
            return false;
        }

        return left.ValueKind switch
        {
            JsonValueKind.String => string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal),
            JsonValueKind.Number => left.TryGetDecimal(out var ld) && right.TryGetDecimal(out var rd) ? ld == rd : left.GetDouble() == right.GetDouble(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => true,
            _ => string.Equals(left.GetRawText(), right.GetRawText(), StringComparison.Ordinal),
        };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
