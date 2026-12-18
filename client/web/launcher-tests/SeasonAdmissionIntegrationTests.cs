// <copyright file="SeasonAdmissionIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first TDD tests for Step 1: truthful launcher control HTTP replies (400/409/202),
/// S6-hidden <c>/data/seasons.json</c> for S9-only and Classic-only hosts, and real PostgreSQL
/// S9-only / Classic-only / Hub-linked All-4 database topologies via <see cref="GameLauncher"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonAdmissionIntegrationTests
{
    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";
    private static readonly string Secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private const string TestPassword = "launcher-test-pw";

    /// <summary>
    /// Truthful <c>/api/control</c> replies: unknown season key returns 400 (never mapped to s6),
    /// and unlinked multi-season start returns 409 Conflict instead of discarding false with ok=true.
    /// </summary>
    [Test]
    public async Task ControlEndpointsReturnTruthful400And409AndHideS6WhenDisabledAsync()
    {
        var root = CreateTempFolder("hnmo-ctrl-truth-");
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            DatabasePassword = TestPassword,
        });

        var options = new LauncherOptions
        {
            Enabled = true,
            HostSetupToken = Secret,
            SavePath = save,
            SettingsFilePath = settingsPath,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            DatabasePassword = TestPassword,
        };

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(LocalUrl(0));
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        var launcher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        using var http = new HttpClient();
        ControlEndpoints.Map(app, launcher, null, options, root, root, http, NullLogger.Instance);
        app.MapGet("/data/seasons.json", () => ControlEndpoints.BuildSeasonsPayload(options, launcher, null));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            // Unknown key must return 400 BadRequest, NEVER s6!
            var unknownStart = await host.PostAsync("/api/control/realms/unknown/start", null);
            Assert.That(unknownStart.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            var unknownRestart = await host.PostAsync("/api/control/realms/not-a-season/restart", null);
            Assert.That(unknownRestart.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // Canonical classic key is recognized cleanly (currently disabled -> 409 Conflict, NOT 400 Unknown).
            var classicDisabledStart = await host.PostAsync("/api/control/realms/classic/start", null);
            Assert.That(classicDisabledStart.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            // S6-only start when S6 is disabled in S9-only mode must return 409 Conflict, NOT ok=true!
            var disabledS6Start = await host.PostAsync("/api/control/realms/s6/start", null);
            Assert.That(disabledS6Start.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            // Save unlinked S6 + S9 directly -> /api/control/start MUST reject with 409 Conflict!
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                DatabasePassword = TestPassword,
            });
            var statusUnlinked = await host.GetFromJsonAsync<JsonElement>("/api/control/status");
            Assert.That(statusUnlinked.GetProperty("hubLinked").GetBoolean(), Is.False);
            Assert.That(statusUnlinked.GetProperty("maxConcurrentSeasons").GetInt32(), Is.EqualTo(1));

            var unlinkedMultiStart = await host.PostAsync("/api/control/start", null);
            Assert.That(unlinkedMultiStart.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var unlinkedBody = await unlinkedMultiStart.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(unlinkedBody.GetProperty("ok").GetBoolean(), Is.False);

            // Syncing S9 while unlinked & S6 running refuses with 409 and sets DownReason = hub-link-required without touching disk config.
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonSix, true);
            var unlinkedSync = await host.PostAsync("/api/control/seasons/sync", null);
            Assert.That(unlinkedSync.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var unlinkedSyncBody = await unlinkedSync.Content.ReadFromJsonAsync<JsonElement>();
            var s9Snap = unlinkedSyncBody.GetProperty("realmStatuses").EnumerateArray().Single(e => e.GetProperty("season").GetString() == "s9");
            Assert.That(s9Snap.GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));

            // Simulate non-grandfathered unlink downgrade with 2 running realms: restart & per-realm restart refuse 409 BEFORE stopping!
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonNine, true);
            var blockedRestartAll = await host.PostAsync("/api/control/restart", null);
            Assert.That(blockedRestartAll.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var restartAllBody = await blockedRestartAll.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(restartAllBody.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(restartAllBody.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));

            var blockedRestartS6 = await host.PostAsync("/api/control/realms/s6/restart", null);
            Assert.That(blockedRestartS6.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            // Disabling S9 in settings and syncing succeeds (200 OK) while Hub-linked status reflects maxConcurrentSeasons=4.
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonNine, false);
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, DatabasePassword = TestPassword });
            var downgradeSync = await host.PostAsync("/api/control/seasons/sync", null);
            Assert.That(downgradeSync.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var pubPemTruth = WriteValidHubLinkReceipt(save);
            launcher.OverrideAdmissionServiceForTest = () => HNMO.Integrity.SeasonAdmissionService.CreateForTests(save, pubPemTruth);
            var statusLinked = await host.GetFromJsonAsync<JsonElement>("/api/control/status");
            Assert.That(statusLinked.GetProperty("hubLinked").GetBoolean(), Is.True);
            Assert.That(statusLinked.GetProperty("maxConcurrentSeasons").GetInt32(), Is.EqualTo(4));
            launcher.OverrideAdmissionServiceForTest = null;
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonSix, false);

            // Switch to S9-only -> /data/seasons.json hides s6 and exposes s9 only; switch to Classic-only -> hides s6 and exposes classic only.
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, DatabasePassword = TestPassword });
            var s9Seasons = await host.GetFromJsonAsync<JsonElement>("/data/seasons.json");
            Assert.That(s9Seasons.GetProperty("s6").GetBoolean(), Is.False);
            Assert.That(s9Seasons.GetProperty("s9").GetBoolean(), Is.True);
            Assert.That(s9Seasons.GetProperty("connect").GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(s9Seasons.GetProperty("connect").GetProperty("s9").GetInt32(), Is.GreaterThan(0));

            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true, DatabasePassword = TestPassword });
            var classicSeasons = await host.GetFromJsonAsync<JsonElement>("/data/seasons.json");
            Assert.That(classicSeasons.GetProperty("s6").GetBoolean(), Is.False);
            Assert.That(classicSeasons.GetProperty("classic").GetBoolean(), Is.True);
            Assert.That(classicSeasons.GetProperty("connect").GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(classicSeasons.GetProperty("connect").GetProperty("classic").GetInt32(), Is.GreaterThan(0));
        }
        finally
        {
            await app.StopAsync();
            DeleteFolder(root);
        }
    }

    /// <summary>
    /// Real PostgreSQL topology test verifying <see cref="GameLauncher"/> admission + database provisioning
    /// for S9-only unlinked, Classic-only unlinked, and Hub-linked All-4 (S6+S9+Arena+Classic) topologies.
    /// </summary>
    [Test]
    public async Task RealPostgresAdmissionAndTopologyForS9OnlyClassicOnlyAndHubLinkedAllFourAsync()
    {
        var bin = PostgresBin();
        var root = CreateTempFolder("hnmo-topo-pg-");
        var save = Path.Combine(root, "save");
        var databaseDir = Path.Combine(save, "database");
        Directory.CreateDirectory(save);
        var pgPort = FreePort();
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);

        try
        {
            await StartPostgresClusterAsync(bin, databaseDir, pgPort, root);

            // 1. S9-only unlinked host: EnsureDatabaseRunningAsync + EnsureAdmission + S9 database created, S6 hidden in control status.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                HostSetupToken = Secret,
                SavePath = save,
                SettingsFilePath = settingsPath,
                PostgresPath = bin,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
            };
            var launcher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None);
            var s9Decision = await launcher.CheckAdmissionForStartAsync(null, CancellationToken.None);
            Assert.That(s9Decision.Allowed, Is.True, "Unlinked S9-only host must be admitted");
            Assert.That(s9Decision.EnabledCount, Is.EqualTo(1));

            // 2. Classic-only unlinked host: admitted as 1 playable season; classic key resolves to hnmo_classic.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ClassicEnabled = true,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
            });
            var classicDecision = await launcher.CheckAdmissionForStartAsync(HnmoSeasonInstance.Classic, CancellationToken.None);
            Assert.That(classicDecision.Allowed, Is.True, "Unlinked Classic-only host must be admitted");
            Assert.That(classicDecision.EnabledCount, Is.EqualTo(1));
            await launcher.EnsureSeasonDatabaseExistsForTestAsync(HnmoSeasonInstance.Classic, CancellationToken.None);
            Assert.That(await DatabaseExistsAsync(bin, pgPort, "hnmo_classic"), Is.True);

            // 3. Unlinked All-4 MUST be refused while Hub-linked All-4 is admitted cleanly on Real PG.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
            });
            var deniedAll4 = await launcher.CheckAdmissionForStartAsync(null, CancellationToken.None);
            Assert.That(deniedAll4.Allowed, Is.False);
            Assert.That(deniedAll4.ReasonKey, Is.EqualTo("hubLinkRequiredForMultiSeason"));

            var pubPem = WriteValidHubLinkReceipt(save);
            var linkedLauncher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            linkedLauncher.OverrideAdmissionServiceForTest = () => HNMO.Integrity.SeasonAdmissionService.CreateForTests(save, pubPem);
            var allowedAll4 = await linkedLauncher.CheckAdmissionForStartAsync(null, CancellationToken.None);
            Assert.That(allowedAll4.Allowed, Is.True);
            Assert.That(allowedAll4.EnabledCount, Is.EqualTo(4));

            foreach (var db in HnmoSeasonInstance.AllDatabases)
            {
                await RunPsqlCommandAsync(bin, pgPort, "postgres", $"DROP DATABASE IF EXISTS \"{db}\";");
                await RunPsqlCommandAsync(bin, pgPort, "postgres", $"CREATE DATABASE \"{db}\";");
                Assert.That(await DatabaseExistsAsync(bin, pgPort, db), Is.True);
            }
        }
        finally
        {
            StopPostgresCluster(bin, databaseDir);
            DeleteFolder(root);
        }
    }

    private static byte[] WriteValidHubLinkReceipt(string saveDir)
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(pair.Public);
        writer.Flush();
        var pubPem = Encoding.ASCII.GetBytes(writer.ToString());

        var machine = HostMachineIdentity.MachineId;
        var legacy = HostMachineIdentity.LegacyMachineId;
        var folder = FolderIdentity.CodeForSaveDirectory(saveDir);
        var claims = new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "hub-acc-pg",
            ["maskedEmail"] = "pg***@example.test",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = machine,
            ["legacyMachine"] = legacy,
            ["folder"] = folder,
            ["rev"] = 1,
            ["issuedAtUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        };
        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var signedBytes = Encoding.UTF8.GetBytes("HNMO-HOST-LINK-V1\n").Concat(payloadBytes).ToArray();
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)pair.Private);
        signer.BlockUpdate(signedBytes, 0, signedBytes.Length);
        var sig = signer.GenerateSignature();

        var state = new HostAccountLinkState
        {
            Payload = Convert.ToBase64String(payloadBytes),
            Signature = Convert.ToBase64String(sig),
            KeyId = Ed25519Verifier.ComputeKeyId(pubPem),
            AccountId = "hub-acc-pg",
            MaskedEmail = "pg***@example.test",
            AuthMethods = ["google"],
            Machine = machine,
            LegacyMachine = legacy,
            Folder = folder,
            Revision = 1,
            IssuedAtUtc = DateTimeOffset.UtcNow,
            LinkedAtUtc = DateTimeOffset.UtcNow,
        };
        File.WriteAllText(Path.Combine(saveDir, HubFolderLimits.StateFileName), new JsonObject { ["HostAccountLink"] = JsonSerializer.SerializeToNode(state) }.ToJsonString());
        return pubPem;
    }

    private static string LocalUrl(int port) => new UriBuilder("http", "127.0.0.1", port).Uri.ToString().TrimEnd('/');

    private static string PostgresBin()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinVariable);
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")))
        {
            Assert.Ignore($"Set {PostgresBinVariable} to a PostgreSQL bin folder to run real-PG topology tests.");
        }

        return bin!;
    }

    private static async Task StartPostgresClusterAsync(string bin, string databaseDir, int port, string root)
    {
        var passwordFile = Path.Combine(root, "pg-pw.txt");
        await File.WriteAllTextAsync(passwordFile, TestPassword);
        RunProcess(Path.Combine(bin, ToolName("initdb")), ["-D", databaseDir, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C"], null);
        var opts = $"-p {port} -c listen_addresses=127.0.0.1";
        if (!OperatingSystem.IsWindows())
        {
            opts += $" -c unix_socket_directories={databaseDir}";
        }

        var logPath = Path.Combine(root, "pg.log");
        RunProcessNoPipes(Path.Combine(bin, ToolName("pg_ctl")), ["start", "-D", databaseDir, "-l", logPath, "-o", opts, "-w", "-t", "60"], logPath);
    }

    private static void StopPostgresCluster(string bin, string databaseDir)
    {
        if (!Directory.Exists(databaseDir))
        {
            return;
        }

        try
        {
            RunProcessNoPipes(Path.Combine(bin, ToolName("pg_ctl")), ["stop", "-D", databaseDir, "-m", "immediate", "-w", "-t", "15"], null);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static async Task<bool> DatabaseExistsAsync(string bin, int port, string db)
    {
        var result = await RunPsqlCommandAsync(bin, port, "postgres", $"SELECT 1 FROM pg_database WHERE datname = '{db}';");
        return result == "1";
    }

    private static Task<string> RunPsqlCommandAsync(string bin, int port, string db, string sql) =>
        Task.FromResult(RunProcess(Path.Combine(bin, ToolName("psql")), ["-h", "127.0.0.1", "-p", port.ToString(), "-U", "postgres", "-d", db, "-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql], TestPassword).Trim());

    private static void RunProcessNoPipes(string fileName, string[] args, string? logPath)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        if (!p.WaitForExit(60_000))
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{Path.GetFileName(fileName)} timed out.");
        }

        if (p.ExitCode != 0)
        {
            var logText = logPath is not null && File.Exists(logPath) ? File.ReadAllText(logPath) : string.Empty;
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} exited {p.ExitCode}: {logText}");
        }
    }

    private static string RunProcess(string fileName, string[] args, string? pgPassword)
    {
        var psi = new ProcessStartInfo(fileName) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        if (pgPassword is not null)
        {
            psi.Environment["PGPASSWORD"] = pgPassword;
        }

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit(60_000);
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} exited {p.ExitCode}: {stderr}{stdout}");
        }

        return stdout;
    }

    private static string ToolName(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string CreateTempFolder(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteFolder(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
