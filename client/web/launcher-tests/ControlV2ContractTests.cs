// <copyright file="ControlV2ContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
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
        AssertMatchesSchema(statusSchema, statusFixture, "status.fixture");
        AssertMatchesSchema(statusSchema, statusJson, "status.dto");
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
            ControlV2Endpoints.Map(app, launcher: null, options, dir.FullName, http, updater, readiness: null, devices, () => null, NullLogger.Instance);
            await app.StartAsync();

            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostToken);

                using var statusResp = await client.GetAsync("/api/control/v2/status");
                Assert.That((int)statusResp.StatusCode, Is.EqualTo(200));
                using var statusDoc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync());
                Assert.That(statusDoc.RootElement.GetProperty("adminUrl").GetString(), Is.EqualTo(options.PrimaryAdminUrl));

                using var lockResp = await client.PostAsync(
                    "/api/control/v2/emergency-lock",
                    new StringContent("{\"confirm\":true}", Encoding.UTF8, "application/json"));
                Assert.That((int)lockResp.StatusCode, Is.EqualTo(200));
                using var lockDoc = JsonDocument.Parse(await lockResp.Content.ReadAsStringAsync());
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
        var errors = ValidateSchema(schema, payload, "$");
        Assert.That(errors, Is.Empty, $"{label} failed JSON Schema validation:\n{string.Join("\n", errors)}");
    }

    private static List<string> ValidateSchema(JsonElement schema, JsonElement value, string path)
    {
        var errors = new List<string>();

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
                    errors.AddRange(ValidateSchema(itemsSchema, item, $"{path}[{idx}]"));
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
                    errors.AddRange(ValidateSchema(propSchema, prop.Value, $"{path}.{prop.Name}"));
                }
                else if (hasAdditional && additionalProp.ValueKind == JsonValueKind.False)
                {
                    errors.Add($"{path}.{prop.Name}: additional property is not allowed");
                }
                else if (hasAdditional && additionalProp.ValueKind == JsonValueKind.Object)
                {
                    errors.AddRange(ValidateSchema(additionalProp, prop.Value, $"{path}.{prop.Name}"));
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
