// <copyright file="ObfuscatedBridgeJsonTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;

/// <summary>
/// Verifies that source-generated STJ metadata (<see cref="BridgeJsonContext"/>) and
/// <c>obfuscar-bridge.xml.in</c> keep all Minimal API bridge endpoints working in obfuscated Release builds.
/// </summary>
[TestFixture]
public sealed class ObfuscatedBridgeJsonTests
{
    private static readonly string Secret = Convert.ToHexString(Enumerable.Repeat((byte)0xAB, 32).ToArray()).ToLowerInvariant();

    [Test]
    public void BridgeJsonContext_CoversAllEndpointDtos_AndRoundTrips()
    {
        var requiredTypes = new[]
        {
            typeof(HostWindowMessageDto),
            typeof(HostWindowKickDto),
            typeof(HostWindowToggleDto),
            typeof(HostWindowThemeDto),
            typeof(HostWindowCountdownDto),
            typeof(HostRecentEvent),
            typeof(HostWindowRealmEnabledDto),
            typeof(HostWindowRealmSwitch),
            typeof(IReadOnlyList<HostWindowRealmSwitch>),
            typeof(HostWindowRealmSwitchDecision),
            typeof(ControlAutoStartRequest),
            typeof(ControlServiceRequest),
            typeof(ControlBackupRequest),
            typeof(ControlRestoreRequest),
            typeof(ControlSnapshotActionRequest),
            typeof(ControlClientUpdatePublishRequest),
            typeof(CloudflaredTunnelStatus),
            typeof(CloudflaredStartRequest),
            typeof(ClientDownloadSeason),
            typeof(ClientDownloadSeasonSelection),
            typeof(ClientDownloadMetadata),
            typeof(HNMO.Web.ClientUpdateService.Manifest),
            typeof(HNMO.Web.ClientUpdateService.ManifestFile),
            typeof(RealmActionOutcome),
            typeof(RealmOperationOutcome),
            typeof(StopAllReport),
            typeof(ShutdownOutcome),
            typeof(RestoreExecutionOutcome),
            typeof(ControlOperationResult),
            typeof(HostUpdateState),
            typeof(HostUpdateAction),
            typeof(HostUpdateOutcome),
            typeof(HostUpdateView),
            typeof(HostUpdatePopupRequest),
            typeof(HubDownloadStatus),
            typeof(LatestRelease),
            typeof(GoogleSignInRequest),
            typeof(RegisterRequest),
            typeof(RealmEndpointInfo),
            typeof(RealmEndpointSnapshot),
            typeof(RealmSource),
            typeof(EndpointCheck),
            typeof(RealmReadinessState),
            typeof(RelayDecision),
            typeof(RelayEndpoint),
            typeof(StartupSnapshot),
            typeof(HostWindowStartupInfo),
            typeof(UpdateFile),
            typeof(UpdateManifest),
            typeof(UpdatePlan),
            typeof(UpdateStatus),
            typeof(MaintenanceSettings),
            typeof(BackupInfo),
            typeof(BackupFailure),
            typeof(DiskUsageReport),
            typeof(CrashIncident),
            typeof(RestoreSnapshotInfo),
            typeof(UpdateCheckResult),
            typeof(HostSettings),
            typeof(HostBrandSettings),
            typeof(HostHubLinkStatus),
            typeof(UpnpStatusSnapshot),
            typeof(UpnpPortMappingRequest),
            typeof(IReadOnlyList<UpnpPortMappingRequest>),
            typeof(UpnpApplyOptions),
            typeof(ControlV2ErrorResponse),
            typeof(ControlV2OperationResponse),
            typeof(ControlV2StatusResponse),
            typeof(ControlV2SharedHostStatus),
            typeof(ControlV2PlayersResponse),
            typeof(ControlV2LogsResponse),
            typeof(ControlV2BackupsResponse),
            typeof(ControlV2EmergencyLockRequest),
            typeof(ControlV2UpdateRequest),
            typeof(ControlV2RestartRequest),
            typeof(ControlV2RestoreRequest),
            typeof(IReadOnlyList<PairedDeviceView>),
            typeof(List<PairedDeviceRecord>),
        };

        foreach (var type in requiredTypes)
        {
            Assert.That(
                BridgeJsonContext.Default.GetTypeInfo(type),
                Is.Not.Null,
                $"BridgeJsonContext is missing [JsonSerializable(typeof({type.FullName}))].");
        }

        var sw = new HostWindowRealmSwitch("s6", true, true, null, null, null, ["s9", "arena"]);
        var json = JsonSerializer.Serialize(sw, BridgeJsonContext.Default.HostWindowRealmSwitch);
        var roundTripped = JsonSerializer.Deserialize(json, BridgeJsonContext.Default.HostWindowRealmSwitch);
        Assert.That(json, Does.Contain("\"restarts\":[\"s9\",\"arena\"]"));
        Assert.That(roundTripped! with { Restarts = sw.Restarts }, Is.EqualTo(sw));
        Assert.That(roundTripped.Restarts, Is.EqualTo(sw.Restarts));

        var toggle = JsonSerializer.Deserialize("{\"enabled\":true}", BridgeJsonContext.Default.HostWindowToggleDto);
        Assert.That(toggle?.Enabled, Is.True);

        // The confirmation to restore an older backup, and what the backup list says about encryption and checksums.
        var restore = JsonSerializer.Deserialize("{\"fileName\":\"a.zip\",\"allowLegacyUnverified\":true}", BridgeJsonContext.Default.ControlRestoreRequest);
        Assert.That(restore, Is.EqualTo(new ControlRestoreRequest("a.zip", AllowLegacyUnverified: true)));
        var backup = new BackupInfo("a.zip", 1, "2026-12-22 13:00", IsEncrypted: true, HasChecksums: true, IsLegacyFormat: true);
        var backupJson = JsonSerializer.Serialize(backup, BridgeJsonContext.Default.BackupInfo);
        Assert.That(backupJson, Does.Contain("\"isEncrypted\":true").And.Contain("\"hasChecksums\":true").And.Contain("\"isLegacyFormat\":true"));
        Assert.That(JsonSerializer.Deserialize(backupJson, BridgeJsonContext.Default.BackupInfo), Is.EqualTo(backup));
        var failure = new BackupFailure(new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.Zero), Automatic: true);
        Assert.That(JsonSerializer.Deserialize(JsonSerializer.Serialize(failure, BridgeJsonContext.Default.BackupFailure), BridgeJsonContext.Default.BackupFailure), Is.EqualTo(failure));

        // Port forwarding: what isn't sent keeps its default, and a port in the answer has its name.
        Assert.That(JsonSerializer.Deserialize("{\"enabled\":true,\"includeWebPort\":false}", BridgeJsonContext.Default.UpnpApplyOptions), Is.EqualTo(new UpnpApplyOptions(true, IncludeWebPort: false)));
        IReadOnlyList<UpnpPortMappingRequest> ports = [new(8080, 8080, "TCP", "web", null, "HNMO")];
        Assert.That(JsonSerializer.Serialize(ports, BridgeJsonContext.Default.IReadOnlyListUpnpPortMappingRequest), Does.Contain("\"internalPort\":8080").And.Contain("\"protocol\":\"TCP\""));

        // The note of an earlier build has the names in capitals.
        Assert.That(JsonSerializer.Deserialize("{\"At\":\"2026-12-24T08:00:00+00:00\",\"Automatic\":true}", BridgeJsonContext.Default.BackupFailure), Is.EqualTo(failure));
    }

    [Test]
    [Timeout(180_000)]
    public async Task ObfuscatedBridge_ControlStatusAndSummary_Return200WithValidJsonAsync()
    {
        var nodeBin = FindExecutable("node", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe"));
        var obfuscarBin = FindExecutable(
            OperatingSystem.IsWindows() ? "obfuscar.console.exe" : "obfuscar.console",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools", OperatingSystem.IsWindows() ? "obfuscar.console.exe" : "obfuscar.console"));

        if (nodeBin is null || obfuscarBin is null)
        {
            Assert.Ignore($"Skipping live Obfuscar bridge test (node={nodeBin ?? "<missing>"}, obfuscar.console={obfuscarBin ?? "<missing>"}).");
            return;
        }

        var repoRoot = FindRepoRoot();
        var bridgeProj = Path.Combine(repoRoot, "client", "web", "bridge", "HNMO.Web.csproj");
        var obfuscarConfig = Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "obfuscar-bridge.xml.in");
        var obfuscarRunner = Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "run-obfuscar.mjs");

        var tmpDir = Path.Combine(Path.GetTempPath(), "hnmo-obf-bridge-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            TestContext.Progress.WriteLine("[1] Staging prebuilt HNMO.Web output...");
            var bridgeOutDir = Path.Combine(repoRoot, "client", "web", "bridge", "bin", "Release", "net10.0");
            if (!File.Exists(Path.Combine(bridgeOutDir, "HNMO.runtimeconfig.json")))
            {
                bridgeOutDir = Path.Combine(repoRoot, "client", "web", "bridge", "bin", "Debug", "net10.0");
            }

            CopyDirectory(bridgeOutDir, tmpDir);
            TestContext.Progress.WriteLine("[2] Running Obfuscar...");
            RunTool(nodeBin, $"\"{obfuscarRunner}\" --config \"{obfuscarConfig}\" --in-dir \"{tmpDir}\" --net-major 10", repoRoot);
            TestContext.Progress.WriteLine("[3] Starting obfuscated HNMO.dll...");

            Directory.CreateDirectory(Path.Combine(tmpDir, "wwwroot"));
            var saveDir = Path.Combine(tmpDir, "save");
            Directory.CreateDirectory(saveDir);
            HostSettingsStore.Save(Path.Combine(saveDir, HostSettingsStore.FileName), new HostSettings());

            var port = GetFreeTcpPort();
            var psi = new ProcessStartInfo("dotnet", $"\"{Path.Combine(tmpDir, "HNMO.dll")}\" --Launcher:Enabled=false --Launcher:SavePath=save --HNMO:WebRoot=wwwroot --Launcher:WebPort={port} --urls=http://127.0.0.1:{port}")
            {
                WorkingDirectory = tmpDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.Environment["HNMO_HOST_SETUP_TOKEN"] = Secret;

            // Backups are encrypted; the key of this computer must not be used or created by a test.
            var backupKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
            psi.Environment[BackupCrypto.KeyEnvironmentVariableName] = Convert.ToBase64String(backupKey);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start obfuscated HNMO.dll");
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (stdout)
                    {
                        stdout.AppendLine(e.Data);
                    }
                }
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (stderr)
                    {
                        stderr.AppendLine(e.Data);
                    }
                }
            };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            try
            {
                using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(20) };
                var healthy = false;
                for (var i = 0; i < 40; i++)
                {
                    if (proc.HasExited)
                    {
                        break;
                    }

                    try
                    {
                        var h = await http.GetAsync("/health");
                        if (h.StatusCode == HttpStatusCode.OK)
                        {
                            healthy = true;
                            break;
                        }
                    }
                    catch
                    {
                    }

                    await Task.Delay(250);
                }

                Assert.That(healthy, Is.True, $"Obfuscated HNMO.dll did not become healthy.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");

                http.DefaultRequestHeaders.Add("X-HNMO-Host-Token", Secret);

                using (var statusResp = await http.GetAsync("/api/control/status"))
                {
                    var body = await statusResp.Content.ReadAsStringAsync();
                    Assert.That(statusResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
                    using var doc = JsonDocument.Parse(body);
                    Assert.That(doc.RootElement.TryGetProperty("database", out _), Is.True, body);
                    Assert.That(doc.RootElement.TryGetProperty("disk", out _), Is.True, body);
                    Assert.That(doc.RootElement.TryGetProperty("ports", out _), Is.True, body);
                }

                using (var summaryResp = await http.GetAsync("/api/control/host-window/summary"))
                {
                    var body = await summaryResp.Content.ReadAsStringAsync();
                    Assert.That(summaryResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
                    using var doc = JsonDocument.Parse(body);
                    Assert.That(doc.RootElement.TryGetProperty("maintenanceMode", out _), Is.True, body);
                    Assert.That(doc.RootElement.TryGetProperty("weekendBoost", out _), Is.True, body);
                    Assert.That(doc.RootElement.TryGetProperty("realmSwitches", out var switches) && switches.ValueKind == JsonValueKind.Array && switches.GetArrayLength() > 0, Is.True, body);
                    Assert.That(doc.RootElement.TryGetProperty("addresses", out _), Is.True, body);
                }

                using (var portsResp = await http.GetAsync("/api/control/ports"))
                {
                    Assert.That(portsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                }

                using (var maintResp = await http.PostAsync("/api/control/host-window/restart-countdown/cancel", content: null))
                {
                    Assert.That(maintResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                }

                // Verify /api/control/host-window/maintenance and /weekend-boost record distinct recent-event messages.
                foreach (var (endpoint, enabled, expectedMsg) in new[]
                {
                    ("/api/control/host-window/maintenance", true, "Maintenance mode enabled."),
                    ("/api/control/host-window/maintenance", false, "Maintenance mode disabled."),
                    ("/api/control/host-window/weekend-boost", true, "Weekend boost (2x EXP) enabled."),
                    ("/api/control/host-window/weekend-boost", false, "Weekend boost (2x EXP) disabled."),
                })
                {
                    using var reqContent = new StringContent(enabled ? "{\"enabled\":true}" : "{\"enabled\":false}", Encoding.UTF8, "application/json");
                    using var toggleResp = await http.PostAsync(endpoint, reqContent);
                    Assert.That(toggleResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), endpoint);

                    using var summaryAfter = await http.GetAsync("/api/control/host-window/summary");
                    var summaryBody = await summaryAfter.Content.ReadAsStringAsync();
                    Assert.That(summaryAfter.StatusCode, Is.EqualTo(HttpStatusCode.OK), summaryBody);
                    using var sDoc = JsonDocument.Parse(summaryBody);
                    var firstMsg = sDoc.RootElement.GetProperty("recentEvents")[0].GetProperty("message").GetString();
                    Assert.That(firstMsg, Is.EqualTo(expectedMsg), $"{endpoint} ({enabled})");
                }

                // The manual flag of a backup, which protects it from the retention, is written and read by the release build, too.
                foreach (var isManual in new[] { true, false })
                {
                    using var backupContent = isManual ? new StringContent("{\"manual\":true}", Encoding.UTF8, "application/json") : null;
                    using var backupResp = await http.PostAsync("/api/control/backup", backupContent);
                    var backupBody = await backupResp.Content.ReadAsStringAsync();
                    Assert.That(backupResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), backupBody);
                    using var backupDoc = JsonDocument.Parse(backupBody);
                    var fileName = backupDoc.RootElement.GetProperty("backup").GetProperty("fileName").GetString()!;
                    var backupPath = Path.Combine(saveDir, "backups", fileName);
                    Assert.That(BackupCrypto.IsEncryptedFile(backupPath), Is.True);
                    Assert.That(ControlOperations.ReadBackupContents(backupPath, backupKey)!.Manual, Is.EqualTo(isManual));
                    await Task.Delay(1100); // the name of a backup has its time in seconds
                }

                // There is no database here, so both backups lack the players' data: the host window is told so.
                using (var summaryResp = await http.GetAsync("/api/control/host-window/summary"))
                {
                    using var doc = JsonDocument.Parse(await summaryResp.Content.ReadAsStringAsync());
                    var failure = doc.RootElement.GetProperty("backupFailure");
                    Assert.That(failure.ValueKind, Is.EqualTo(JsonValueKind.Object));
                    Assert.That(failure.GetProperty("automatic").GetBoolean(), Is.False);
                }

                await CheckRemoteControlAsync(http, saveDir);

                Assert.That(stdout.ToString(), Does.Not.Contain("NotSupportedException"));
                Assert.That(stderr.ToString(), Does.Not.Contain("NotSupportedException"));
            }
            finally
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(5_000);
                }
            }
        }
        finally
        {
            try
            {
                Directory.Delete(tmpDir, true);
            }
            catch
            {
            }
        }
    }

    // Pairing, the saved device file, the names of the roles and the bodies of version 2 in a release build.
    private static async Task CheckRemoteControlAsync(HttpClient host, string saveDir)
    {
        static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");
        static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
        {
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync();
                Assert.That(response.StatusCode, Is.EqualTo(expected), body);
                using var doc = JsonDocument.Parse(body);
                return doc.RootElement.Clone();
            }
        }

        var pairing = await ReadAsync(await host.PostAsync("/api/control/pairing/start", Json("{\"role\":\"Operator\"}")), HttpStatusCode.OK);
        using var device = new HttpClient { BaseAddress = host.BaseAddress, Timeout = host.Timeout };
        var issued = await ReadAsync(
            await device.PostAsync("/api/control/pairing/redeem", Json($"{{\"code\":\"{pairing.GetProperty("code").GetString()}\",\"name\":\"Office\"}}")),
            HttpStatusCode.OK);
        Assert.That(issued.GetProperty("role").GetString(), Is.EqualTo("Operator"));
        using (var saved = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(saveDir, ControlOperations.PairedDevicesFileName))))
        {
            Assert.That(saved.RootElement[0].GetProperty("name").GetString(), Is.EqualTo("Office"));
            Assert.That(saved.RootElement[0].GetProperty("tokenHash").GetString(), Has.Length.EqualTo(64));
        }

        device.DefaultRequestHeaders.Authorization = new("Bearer", issued.GetProperty("token").GetString());
        var status = await ReadAsync(await device.GetAsync("/api/control/v2/status"), HttpStatusCode.OK);
        Assert.That(status.GetProperty("mode").GetString(), Is.EqualTo("shared").Or.EqualTo("perSeason"));
        Assert.That(status.GetProperty("realms").GetArrayLength(), Is.EqualTo(4));
        Assert.That(status.GetProperty("realms")[3].GetProperty("displayName").GetString(), Is.EqualTo("Classic 0.97d"));
        Assert.That(status.GetProperty("disk").GetProperty("totalBytes").GetInt64(), Is.GreaterThan(0));

        var refused = await ReadAsync(await device.PostAsync("/api/control/v2/restore", Json("{\"fileName\":\"a.zip\"}")), HttpStatusCode.Forbidden);
        Assert.That(refused.GetProperty("details").GetProperty("requiredRole").GetString(), Is.EqualTo("Administrator"));
        Assert.That(refused.GetProperty("details").GetProperty("actualRole").GetString(), Is.EqualTo("Operator"));

        // The body is read by name: with a file name it gets as far as asking for the name of the computer.
        var unconfirmed = await ReadAsync(await host.PostAsync("/api/control/v2/restore", Json("{\"fileName\":\"a.zip\"}")), HttpStatusCode.BadRequest);
        Assert.That(unconfirmed.GetProperty("error").GetString(), Is.EqualTo("confirmation_required"));
        var missing = await ReadAsync(await host.PostAsync("/api/control/v2/restore", Json($"{{\"fileName\":\"a.zip\",\"confirmText\":\"{Environment.MachineName}\"}}")), HttpStatusCode.NotFound);
        Assert.That(missing.GetProperty("error").GetString(), Is.EqualTo("backup_not_found"));

        var devices = await ReadAsync(await host.GetAsync("/api/control/devices"), HttpStatusCode.OK);
        Assert.That(devices.GetProperty("devices")[0].GetProperty("name").GetString(), Is.EqualTo("Office"));
        var backups = await ReadAsync(await device.GetAsync("/api/control/v2/backups"), HttpStatusCode.OK);
        Assert.That(backups.GetProperty("backups")[0].GetProperty("fileName").GetString(), Does.EndWith(".zip"));
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VERSION")) && Directory.Exists(Path.Combine(dir.FullName, "client", "web", "bridge")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate HNMO repository root.");
    }

    private static string? FindExecutable(string name, params string[] fallbacks)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        foreach (var fb in fallbacks)
        {
            if (File.Exists(fb))
            {
                return fb;
            }
        }

        return null;
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void RunTool(string fileName, string arguments, string workingDir)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(120_000))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            throw new TimeoutException($"{fileName} {arguments} timed out.");
        }

        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"{fileName} {arguments} failed (exit={proc.ExitCode}):\n{stdout}\n{stderr}");
        }
    }
}
