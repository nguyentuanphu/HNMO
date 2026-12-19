// <copyright file="ControlV2ContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Http;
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
            "http://127.0.0.1:8095",
            healthy: true,
            uptimeSeconds: 3600,
            new ControlV2DiskSummary(50_000_000_000, 100_000_000_000, 250_000_000, false),
            new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
            new ControlV2CrashWatchSummary(true, 0, 0),
            updateAvailable: false,
            [
                new ControlV2RealmStatus("s6", "Season 6.3", true, true, true, true, "ready", 12, 44406, 8095),
                new ControlV2RealmStatus("s9", "Season 9", true, true, true, true, "ready", 8, 44506, 8096),
                new ControlV2RealmStatus("arena", "Arena", true, true, true, true, "ready", 4, 44606, 8097),
                new ControlV2RealmStatus("classic", "Classic 0.97d", true, true, true, true, "ready", 5, 44706, 8098),
            ]);
        var statusJson = JsonSerializer.SerializeToElement(statusDto, CamelJson);
        AssertRequiredFields(statusSchema, statusFixture, "status.fixture");
        AssertRequiredFields(statusSchema, statusJson, "status.dto");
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
        AssertRequiredFields(playersSchema, playersFixture, "players.fixture");
        AssertRequiredFields(playersSchema, playersJson, "players.dto");
        Assert.That(playersJson.GetProperty("realms").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(FourRealms));

        // 3. logs
        var logsFixture = ReadJson(Path.Combine(contractsDir, "logs.fixture.json"));
        var logsSchema = ReadJson(Path.Combine(contractsDir, "logs.schema.json"));
        var logsDto = ControlV2Endpoints.BuildLogsResponse(
            "all",
            [new LogFileEntry("server.log", 1024, "2026-12-20 10:00", false)],
            ["[s6] GameServer ready"]);
        var logsJson = JsonSerializer.SerializeToElement(logsDto, CamelJson);
        AssertRequiredFields(logsSchema, logsFixture, "logs.fixture");
        AssertRequiredFields(logsSchema, logsJson, "logs.dto");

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
            AssertRequiredFields(backupsSchema, backupsFixture, "backups.fixture");
            AssertRequiredFields(backupsSchema, backupsJson, "backups.dto");
            Assert.That(backupsJson.GetProperty("backups")[0].GetProperty("realms").EnumerateArray().Select(r => r.GetString()), Is.EqualTo(FourRealms));
        }
        finally
        {
            backupsDir.Delete(recursive: true);
        }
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

        // Confirmation guards
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(null, "play.example"), Is.False);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(false, null), "play.example"), Is.False);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(true, null), "play.example"), Is.True);
        Assert.That(ControlV2Endpoints.IsEmergencyLockConfirmed(new ControlV2EmergencyLockRequest(false, "play.example"), "play.example"), Is.True);

        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(null, "a.zip", "play.example"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "wrong"), "a.zip", "play.example"), Is.False);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "a.zip"), "a.zip", "play.example"), Is.True);
        Assert.That(ControlV2Endpoints.IsRestoreConfirmed(new ControlV2RestoreRequest("a.zip", "RESTORE"), "a.zip", "play.example"), Is.True);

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

    private static void AssertRequiredFields(JsonElement schema, JsonElement payload, string label)
    {
        Assert.That(payload.ValueKind, Is.EqualTo(JsonValueKind.Object), label);
        foreach (var req in schema.GetProperty("required").EnumerateArray())
        {
            var name = req.GetString()!;
            Assert.That(payload.TryGetProperty(name, out _), Is.True, $"{label} missing required property '{name}'");
        }

        Assert.That(payload.GetProperty("apiVersion").GetString(), Is.EqualTo("v2"), label);
    }
}
