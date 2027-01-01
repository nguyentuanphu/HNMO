// Unit tests of the updater's rules (bridge/Updater.cs): which version is newer, which files an update brings and
// takes away, and that a manifest can't reach outside the HNMO folder or into the save game.
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class UpdaterTests
{
    private string? _previousHub;

    /// <summary>The tests talk to a stub hub: they need a hub address even when the test run turned the real one off.</summary>
    [SetUp]
    public void UseAStubHub()
    {
        this._previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
    }

    /// <summary>Gives the test run its hub setting back.</summary>
    [TearDown]
    public void GiveTheHubSettingBack() => Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);

    [TestCase("1.0.1", "1.0.0", true)]
    [TestCase("1.0.10", "1.0.9", true, Description = "numbers, not text")]
    [TestCase("1.1.0", "1.0.99", true)]
    [TestCase("1.0.0", "1.0.0", false)]
    [TestCase("0.9.0", "1.0.0", false)]
    [TestCase(null, "1.0.0", false)]
    [TestCase("latest", "1.0.0", false)]
    public void NewerVersions(string? offered, string running, bool newer) => Assert.That(HnmoUpdater.IsNewer(offered, running), Is.EqualTo(newer));

    [Test]
    public void AnUpdateBringsTheChangedFilesAndTakesAwayTheGoneOnes()
    {
        var installed = new UpdateManifest("1.0.0", null, [new("server/a.dll", 1, "aa"), new("web/b.js", 1, "bb"), new("old.txt", 1, "cc")]);
        var next = new UpdateManifest("1.0.1", null, [new("server/a.dll", 1, "AA"), new("web/b.js", 1, "b2"), new("new.txt", 1, "dd")]);
        var (copies, removes) = HnmoUpdater.Diff(installed, next);
        Assert.That(copies.Select(c => c.Path), Is.EquivalentTo(new[] { "web/b.js", "new.txt" }), "the same hash in other letters is the same file");
        Assert.That(removes, Is.EqualTo(new[] { "old.txt" }));
    }

    [Test]
    public void AManifestStaysInsideTheFolderAndOutOfTheSaveGame()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-root");
        Assert.That(HnmoUpdater.SafePath(root, "server/HNMO.Startup.dll"), Is.EqualTo(Path.Combine(root, "server", "HNMO.Startup.dll")));
        Assert.That(HnmoUpdater.SafePath(root, "../outside.txt"), Is.Null);
        Assert.That(HnmoUpdater.SafePath(root, "server/../../outside.txt"), Is.Null);
        Assert.That(HnmoUpdater.SafePath(root, "save/hnmo-settings.json"), Is.Null, "the save game is never touched");
        Assert.That(HnmoUpdater.SafePath(root, "web/../save/x"), Is.Null);
        Assert.That(HnmoUpdater.SafePath(root, "/etc/passwd"), Is.Null);
        Assert.That(HnmoUpdater.SafePath(root, ""), Is.Null);
    }

    [Test]
    public async Task AFilesHashIsItsSha256()
    {
        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "HNMO");
        Assert.That(await HnmoUpdater.HashAsync(file), Is.EqualTo(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("HNMO"u8)).ToLowerInvariant()));
        File.Delete(file);
    }

    [Test]
    public void ABackupLeavesOutTheUpdaterAndARestoreNeverWritesIt()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(save, "updates", "runner"));
        File.WriteAllText(Path.Combine(save, "updates", "runner", "HNMO"), "runner");
        File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), "{}");
        try
        {
            var backup = HNMO.Interfaces.ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: null, encrypt: false);
            var zipPath = Path.Combine(save, "backups", backup.FileName);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                Assert.That(zip.Entries.Select(e => e.FullName), Is.EquivalentTo(new[] { "save/hnmo-settings.json", HNMO.Interfaces.ControlOperations.BackupContentsEntryName }));
            }

            // A backup from before this rule, holding the updater's helper: the restore leaves the running helper alone.
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Update))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("save/updates/runner/HNMO").Open()))
                {
                    writer.Write("old runner");
                }

                RefreshFormat2Manifest(zip);
            }

            HNMO.Interfaces.ControlOperations.RestoreBackupZip(save, backup.FileName);
            Assert.That(File.ReadAllText(Path.Combine(save, "updates", "runner", "HNMO")), Is.EqualTo("runner"));
        }
        finally
        {
            Directory.Delete(save, recursive: true);
        }
    }

    [Test]
    public void ABackupLeavesOutTheHostSecretAndARestoreKeepsTheRunningOne()
    {
        // The updater's rollback restores the save game while HNMO already runs again: the older host secret in the backup
        // replaced the running launcher's, and the tray and the host commands got HTTP 403 until the next start.
        var save = Path.Combine(Path.GetTempPath(), "hnmo-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(save);
        File.WriteAllText(Path.Combine(save, "host-setup.token"), "secret of the run that made the backup");
        File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), "{}");
        try
        {
            var backup = HNMO.Interfaces.ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: null, encrypt: false);
            var zipPath = Path.Combine(save, "backups", backup.FileName);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                Assert.That(zip.Entries.Select(e => e.FullName), Is.EquivalentTo(new[] { "save/hnmo-settings.json", HNMO.Interfaces.ControlOperations.BackupContentsEntryName }));
            }

            // A backup from before this rule still holds one: the restore leaves the running secret alone.
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Update))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("save/host-setup.token").Open()))
                {
                    writer.Write("secret of the run that made the backup");
                }

                RefreshFormat2Manifest(zip);
            }

            File.WriteAllText(Path.Combine(save, "host-setup.token"), "secret of the running launcher");
            HNMO.Interfaces.ControlOperations.RestoreBackupZip(save, backup.FileName);
            Assert.That(File.ReadAllText(Path.Combine(save, "host-setup.token")), Is.EqualTo("secret of the running launcher"));
            Assert.That(HostSetupSecret.FileName, Is.EqualTo("host-setup.token"));
        }
        finally
        {
            Directory.Delete(save, recursive: true);
        }
    }

    [Test]
    public async Task TheAdminPanelShowsTheInstallersNewestResultAsync()
    {
        // The installer writes "done" after it started the new version, which had read last.json at its start: the panel
        // showed the result of the update before (here a rollback) until the next restart.
        var root = Path.Combine(Path.GetTempPath(), "hnmo-updater-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "updates"));
        var last = Path.Combine(save, "updates", "last.json");
        try
        {
            File.WriteAllText(last, """{"state":"rolled-back","message":"HNMO 1.0.7 didn't start"}""");
            File.SetLastWriteTimeUtc(last, DateTime.UtcNow.AddMinutes(-30));
            var handler = new StubHubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            Assert.That((await updater.StatusAsync(false, CancellationToken.None)).State, Is.EqualTo("rolled-back"));

            File.WriteAllText(last, """{"state":"done","message":"Updated to HNMO 1.0.8."}""");
            File.SetLastWriteTimeUtc(last, DateTime.UtcNow);
            var status = await updater.StatusAsync(false, CancellationToken.None);
            Assert.That(status.State, Is.EqualTo("done"));
            Assert.That(status.Message, Is.EqualTo("Updated to HNMO 1.0.8."));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task AHalfWrittenResultIsReadAgainOnceWholeAsync()
    {
        // A status asked while the installer writes last.json may see it half-written: that read must not count, even when
        // the whole file then has the same write time.
        var root = Path.Combine(Path.GetTempPath(), "hnmo-updater-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "updates"));
        var last = Path.Combine(save, "updates", "last.json");
        var at = DateTime.UtcNow.AddMinutes(-5);
        try
        {
            var handler = new StubHubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            const string Whole = """{"state":"done","message":"Updated to HNMO 1.0.8."}""";
            File.WriteAllText(last, Whole[..^1] + " "); // same length and time as the whole file, not yet valid
            File.SetLastWriteTimeUtc(last, at);
            Assert.That((await updater.StatusAsync(false, CancellationToken.None)).State, Is.EqualTo("idle"));

            File.WriteAllText(last, Whole);
            File.SetLastWriteTimeUtc(last, at);
            var status = await updater.StatusAsync(false, CancellationToken.None);
            Assert.That(status.State, Is.EqualTo("done"));
            Assert.That(status.Message, Is.EqualTo("Updated to HNMO 1.0.8."));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void ABackupLeavesOutLockFilesAndARestoreNeverWritesOne()
    {
        // A restore over a lock file that a running program holds stopped half-way (the file can't be written).
        var save = Path.Combine(Path.GetTempPath(), "hnmo-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(save, "seats"));
        File.WriteAllText(Path.Combine(save, "seats", "m1.lock"), "held");
        File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), "{}");
        try
        {
            var backup = HNMO.Interfaces.ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: null, encrypt: false);
            var zipPath = Path.Combine(save, "backups", backup.FileName);
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Update))
            {
                Assert.That(zip.Entries.Select(e => e.FullName), Is.EquivalentTo(new[] { "save/hnmo-settings.json", HNMO.Interfaces.ControlOperations.BackupContentsEntryName }));
                using (var writer = new StreamWriter(zip.CreateEntry("save/seats/m1.lock").Open()))
                {
                    writer.Write("old");
                }

                RefreshFormat2Manifest(zip);
            }

            using (new FileStream(Path.Combine(save, "seats", "m1.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.DoesNotThrow(() => HNMO.Interfaces.ControlOperations.RestoreBackupZip(save, backup.FileName));
            }

            Assert.That(File.ReadAllText(Path.Combine(save, "seats", "m1.lock")), Is.EqualTo("held"));
        }
        finally
        {
            Directory.Delete(save, recursive: true);
        }
    }

    [Test]
    public async Task ValidLicenceAppliesHubReturnedFilesWithdrawnAndUnreachableKeepCurrentFilesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-updater-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(root, "server"));
        Directory.CreateDirectory(save);
        try
        {
            var oldBytes = Encoding.UTF8.GetBytes("current-dll");
            var oldHash = Convert.ToHexString(SHA256.HashData(oldBytes)).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(root, "server", "app.dll"), oldBytes);
            File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.0"}""");
            File.WriteAllText(Path.Combine(root, "manifest.json"), JsonSerializer.Serialize(new UpdateManifest("1.0.0", "HNMO-test-stamp", [new("server/app.dll", oldBytes.Length, oldHash)])));

            // 1) No licence: the folder asks as a free host (no licence in the request); with no release offered it keeps
            //    its current files.
            string? freeBody = null;
            var noLicenceHandler = new StubHubHandler(async (req, ct) =>
            {
                Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/update-check"));
                freeBody = await req.Content!.ReadAsStringAsync(ct).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":"none"}""") };
            });
            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(noLicenceHandler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var noLicStatus = await updater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(noLicStatus.Available, Is.False);
            var freeSent = JsonNode.Parse(freeBody!)!.AsObject();
            Assert.That(freeSent["machineId"]!.GetValue<string>(), Is.EqualTo("aaaa1111bbbb2222"));
            Assert.That(freeSent.ContainsKey("licence"), Is.False, "a free host sends no licence");
            Assert.That(freeSent.ContainsKey("licenceId"), Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(root, "server", "app.dll")), Is.EqualTo(oldBytes));

            // Write licence.hnmo
            var payloadJson = """{"licensee":"Minh","maxPlayers":40,"machine":"aaaa1111bbbb2222","id":"L-update-1"}""";
            var licenceText = $$"""{"payload":"{{Convert.ToBase64String(Encoding.UTF8.GetBytes(payloadJson))}}","signature":"c2ln"}""";
            File.WriteAllText(Path.Combine(root, "license.hnmo"), licenceText);

            // 2) Withdrawn licence (403): no update offered, no downloads, current files kept.
            var withdrawnDownloads = 0;
            var withdrawnHandler = new StubHubHandler((req, _) =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/update-check")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"forbidden","reason":"withdrawn"}""") });
                }

                withdrawnDownloads++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });
            var withdrawnUpdater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(withdrawnHandler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var withdrawnStatus = await withdrawnUpdater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(withdrawnStatus.Available, Is.False);
            Assert.That(withdrawnDownloads, Is.Zero);
            Assert.That(File.ReadAllBytes(Path.Combine(root, "server", "app.dll")), Is.EqualTo(oldBytes));

            // 3) Hub unreachable: keeps current files, never throws, never wipes.
            var unreachableHandler = new StubHubHandler((_, _) => throw new HttpRequestException("offline"));
            var unreachableUpdater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(unreachableHandler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var unreachableStatus = await unreachableUpdater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(unreachableStatus.Available, Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(root, "server", "app.dll")), Is.EqualTo(oldBytes));

            // 3b) The hub refuses this licence, but not the server: it asks once more as a free host and gets the update.
            var questions = new List<JsonObject>();
            var asFreeHandler = new StubHubHandler(async (req, ct) =>
            {
                Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/update-check"));
                var question = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct).ConfigureAwait(false))!.AsObject();
                questions.Add(question);
                return question.ContainsKey("licence")
                    ? new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"forbidden","reason":"withdrawn"}""") }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"manifestVersion":"1.0.1","downloadBase":"https://hub.example/api/update-file","token":"free-tok","files":[{"path":"server/app.dll","sha256":"{{new string('a', 64)}}","size":3,"exec":false}]}""") };
            });
            var asFreeUpdater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(asFreeHandler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var asFreeStatus = await asFreeUpdater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(asFreeStatus.Available, Is.True);
            Assert.That(asFreeUpdater.LastCheck.Kind, Is.EqualTo("offered"));
            Assert.That(questions, Has.Count.EqualTo(2));
            Assert.That(questions[1].ContainsKey("licence") || questions[1].ContainsKey("licenceId"), Is.False, "nothing of the refused licence goes along");
            Assert.That(questions[1]["machineId"]!.GetValue<string>(), Is.EqualTo("aaaa1111bbbb2222"));

            // 3c) The second question gets no answer: the host still sees that the hub refused the licence.
            foreach (var isThrown in new[] { false, true })
            {
                var brokenHandler = new StubHubHandler(async (req, ct) => (await req.Content!.ReadAsStringAsync(ct).ConfigureAwait(false)).Contains("\"licence\"", StringComparison.Ordinal)
                    ? new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"forbidden","reason":"withdrawn"}""") }
                    : isThrown ? throw new HttpRequestException("offline") : new HttpResponseMessage(HttpStatusCode.BadGateway));
                var brokenUpdater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(brokenHandler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
                Assert.That((await brokenUpdater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false)).Available, Is.False);
                Assert.That(brokenUpdater.LastCheck.Kind, Is.EqualTo("refused"));
            }

            // 4) Valid licence: /api/update-check returns files + token; only hub-returned changed files are fetched with Bearer token.
            var newBytes = Encoding.UTF8.GetBytes("updated-dll-v2");
            var newHash = Convert.ToHexString(SHA256.HashData(newBytes)).ToLowerInvariant();
            string? checkBody = null;
            string? authHeader = null;
            string? machineHeader = null;
            var validHandler = new StubHubHandler(async (req, ct) =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/update-check")
                {
                    checkBody = await req.Content!.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var answer = $$"""
                    {
                      "manifestVersion": "1.0.1",
                      "notes": "Fix",
                      "downloadBase": "https://hub.example/api/update-file",
                      "token": "short-lived-tok",
                      "files": [{"path": "server/app.dll", "sha256": "{{newHash}}", "size": {{newBytes.Length}}, "exec": false}]
                    }
                    """;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) };
                }

                if (req.RequestUri.ToString() == "https://hub.example/api/update-file?path=server%2Fapp.dll")
                {
                    authHeader = req.Headers.Authorization?.ToString();
                    machineHeader = req.Headers.TryGetValues("X-HNMO-Machine", out var vals) ? vals.FirstOrDefault() : null;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(newBytes) };
                }

                throw new AssertionException("Unexpected URL: " + req.RequestUri);
            });

            var validUpdater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(validHandler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var status = await validUpdater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(status.Available, Is.True);
            Assert.That(status.Latest, Is.EqualTo("1.0.1"));
            var sent = JsonNode.Parse(checkBody!)!;
            Assert.That(sent["licenceId"]!.GetValue<string>(), Is.EqualTo("L-update-1"));
            Assert.That(sent["machineId"]!.GetValue<string>(), Is.EqualTo("aaaa1111bbbb2222"));
            Assert.That(sent["buildStamp"]!.GetValue<string>(), Is.EqualTo("HNMO-test-stamp"));
            Assert.That(Encoding.UTF8.GetString(Convert.FromBase64String(sent["licence"]!.GetValue<string>())), Is.EqualTo(licenceText));

            var plan = await validUpdater.StageAuthorizedUpdateForTestAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(plan, Is.Not.Null);
            Assert.That(authHeader, Is.EqualTo("Bearer short-lived-tok"));
            Assert.That(machineHeader, Is.EqualTo("aaaa1111bbbb2222"));
            Assert.That(plan!.Copies.Select(c => c.Path), Is.EqualTo(new[] { "server/app.dll" }));
            Assert.That(File.ReadAllBytes(Path.Combine(plan.StagingFolder, newHash)), Is.EqualTo(newBytes));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task TheUpdaterResultSaysWhenSeasonSixDataIsStillBeingMovedAsync()
    {
        foreach (var movePending in new[] { true, false })
        {
            var root = Path.Combine(Path.GetTempPath(), "hnmo-updater-move-" + Guid.NewGuid().ToString("N"));
            var save = Path.Combine(root, "save");
            var updateFolder = Path.Combine(save, "updates", "1.0.9");
            var stageDir = Path.Combine(updateFolder, "files");
            var backupDir = Path.Combine(updateFolder, "backup");
            Directory.CreateDirectory(Path.Combine(root, "web"));
            Directory.CreateDirectory(stageDir);
            Directory.CreateDirectory(backupDir);
            File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.8"}""");
            File.WriteAllText(Path.Combine(root, "web", "app.txt"), "v1");
            if (movePending)
            {
                new WorldDataMoveState(WorldDataMoveState.Pending, 1, "1.0.9").Write(save);
            }

            var newBytes = Encoding.UTF8.GetBytes("v2");
            var newVersionBytes = Encoding.UTF8.GetBytes("""{"version":"1.0.9"}""");
            var appSha = Convert.ToHexStringLower(SHA256.HashData(newBytes));
            var versionSha = Convert.ToHexStringLower(SHA256.HashData(newVersionBytes));
            File.WriteAllBytes(Path.Combine(stageDir, appSha), newBytes);
            File.WriteAllBytes(Path.Combine(stageDir, versionSha), newVersionBytes);

            var webPort = FreePort();
            var adminPort = FreePort();
            var plan = new UpdatePlan(
                Root: root,
                FromVersion: "1.0.8",
                ToVersion: "1.0.9",
                StagingFolder: stageDir,
                BackupFolder: backupDir,
                Copies:
                [
                    new UpdateFile("web/app.txt", newBytes.LongLength, appSha),
                    new UpdateFile("version.json", newVersionBytes.LongLength, versionSha),
                ],
                Removes: [],
                BackupZip: null,
                WebPort: webPort,
                AdminPort: adminPort);
            var planPath = Path.Combine(updateFolder, "plan.json");
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));

            var previousTimeout = UpdateApplier.StartTimeout;
            var previousHook = UpdateApplier.StartHnmoForTests;
            WebApplication? server = null;
            try
            {
                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls($"http://127.0.0.1:{webPort}", $"http://127.0.0.1:{adminPort}");
                server = builder.Build();
                server.MapGet("/health", () => "ok");
                server.MapGet("/", () => "ok");

                UpdateApplier.StartTimeout = TimeSpan.FromSeconds(5);
                UpdateApplier.StartHnmoForTests = _ => server.StartAsync().GetAwaiter().GetResult();

                using var exitedParent = Process.Start(new ProcessStartInfo("dotnet", "--version")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                })!;
                await exitedParent.WaitForExitAsync().ConfigureAwait(false);

                var exitCode = await UpdateApplier.RunAsync(planPath, exitedParent.Id).ConfigureAwait(false);
                Assert.That(exitCode, Is.Zero);

                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(save, "updates", "last.json")));
                var last = doc.RootElement;
                Assert.That(last.GetProperty("state").GetString(), Is.EqualTo("done"));

                var handler = new StubHubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
                var updater = new HnmoUpdater(root, save, webPort, adminPort, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
                var status = await updater.StatusAsync(false, CancellationToken.None).ConfigureAwait(false);

                if (movePending)
                {
                    Assert.That(last.GetProperty("messageKey").GetString(), Is.EqualTo("updatedMovingWorldData"));
                    Assert.That(last.GetProperty("message").GetString(), Does.Contain("Updated to HNMO 1.0.9.").And.Contain("Season 6.3 data is still being moved"));
                    Assert.That(status.MessageKey, Is.EqualTo("updatedMovingWorldData"));
                    Assert.That(status.Message, Does.Contain("still being moved"));

                    // Once the move completes, StatusAsync drops the "still being moved" suffix.
                    new WorldDataMoveState(WorldDataMoveState.Done, 0, "1.0.9", "moved").Write(save);
                    var afterDone = await updater.StatusAsync(false, CancellationToken.None).ConfigureAwait(false);
                    Assert.That(afterDone.MessageKey, Is.EqualTo("updated"));
                    Assert.That(afterDone.Message, Is.EqualTo("Updated to HNMO 1.0.9."));

                    // If the move failed instead, StatusAsync does not claim it is still moving.
                    new WorldDataMoveState(WorldDataMoveState.Failed, 1, "1.0.9", "disk-full").Write(save);
                    var afterFailed = await updater.StatusAsync(false, CancellationToken.None).ConfigureAwait(false);
                    Assert.That(afterFailed.MessageKey, Is.EqualTo("updatedMoveFailed"));
                    Assert.That(afterFailed.Message, Does.Contain("wasn't moved").And.Not.Contain("still being moved"));

                    // If last.json itself had "updatedMoveFailed", "Try again" succeeding (Done) or MovedBack must clear it.
                    File.WriteAllText(
                        Path.Combine(save, "updates", "last.json"),
                        """{"state":"done","message":"Updated to HNMO 1.0.9. The Season 6.3 data wasn't moved into its own database; see the Seasons page.","messageKey":"updatedMoveFailed"}""");
                    new WorldDataMoveState(WorldDataMoveState.Failed, 3, "1.0.9", "disk-full").Write(save);
                    var stuckFailed = await updater.StatusAsync(false, CancellationToken.None).ConfigureAwait(false);
                    Assert.That(stuckFailed.MessageKey, Is.EqualTo("updatedMoveFailed"));

                    new WorldDataMoveState(WorldDataMoveState.Done, 0, "1.0.9", WorldDataMoveTexts.Moved).Write(save);
                    var recoveredAfterTryAgain = await updater.StatusAsync(false, CancellationToken.None).ConfigureAwait(false);
                    Assert.That(recoveredAfterTryAgain.MessageKey, Is.EqualTo("updated"));
                    Assert.That(recoveredAfterTryAgain.Message, Is.EqualTo("Updated to HNMO 1.0.9."));

                    File.WriteAllText(
                        Path.Combine(save, "updates", "last.json"),
                        """{"state":"done","message":"Updated to HNMO 1.0.9. The Season 6.3 data wasn't moved into its own database; see the Seasons page.","messageKey":"updatedMoveFailed"}""");
                    new WorldDataMoveState(WorldDataMoveState.Failed, 3, "1.0.9", WorldDataMoveTexts.MovedBack).Write(save);
                    var afterMovedBack = await updater.StatusAsync(false, CancellationToken.None).ConfigureAwait(false);
                    Assert.That(afterMovedBack.MessageKey, Is.EqualTo("updated"));
                    Assert.That(afterMovedBack.Message, Is.EqualTo("Updated to HNMO 1.0.9."));
                }
                else
                {
                    Assert.That(last.GetProperty("messageKey").GetString(), Is.EqualTo("updated"));
                    Assert.That(last.GetProperty("message").GetString(), Is.EqualTo("Updated to HNMO 1.0.9."));
                    Assert.That(status.MessageKey, Is.EqualTo("updated"));
                    Assert.That(status.Message, Is.EqualTo("Updated to HNMO 1.0.9."));
                }
            }
            finally
            {
                UpdateApplier.StartTimeout = previousTimeout;
                UpdateApplier.StartHnmoForTests = previousHook;
                if (server is not null)
                {
                    await server.StopAsync().ConfigureAwait(false);
                    await server.DisposeAsync().ConfigureAwait(false);
                }

                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public async Task SelfConfirmResultSaysWhenSeasonSixDataIsStillBeingMovedAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-selfconfirm-move-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var updateFolder = Path.Combine(save, "updates", "1.0.9");
        Directory.CreateDirectory(updateFolder);
        File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.9"}""");
        new WorldDataMoveState(WorldDataMoveState.Pending, 1, "1.0.9").Write(save);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var web = builder.Build();
        web.MapGet("/health", () => "ok");
        await web.StartAsync().ConfigureAwait(false);
        var webPort = new Uri(web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;

        var adminBuilder = WebApplication.CreateBuilder();
        adminBuilder.Logging.ClearProviders();
        adminBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var admin = adminBuilder.Build();
        admin.MapGet("/", () => "ok");
        await admin.StartAsync().ConfigureAwait(false);
        var adminPort = new Uri(admin.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;

        try
        {
            var plan = new UpdatePlan(root, "1.0.8", "1.0.9", Path.Combine(updateFolder, "files"), Path.Combine(updateFolder, "backup"), [], [], null, webPort, adminPort);
            File.WriteAllText(Path.Combine(updateFolder, "plan.json"), JsonSerializer.Serialize(plan));
            File.WriteAllText(Path.Combine(updateFolder, UpdateApplier.JournalFileName), string.Empty);
            UpdateApplier.WriteVerifyMarker(updateFolder, UpdateApplier.VerifyMarker.For(plan, started: true));

            var confirmed = await UpdateApplier.ConfirmWhenHealthyAsync(root, webPort, adminPort, CancellationToken.None).ConfigureAwait(false);
            Assert.That(confirmed, Is.EqualTo(updateFolder));

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(save, "updates", "last.json")));
            Assert.That(doc.RootElement.GetProperty("state").GetString(), Is.EqualTo("done"));
            Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("updatedMovingWorldData"));
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("Updated to HNMO 1.0.9.").And.Contain("Season 6.3 data is still being moved"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task AnOlderInstallerResultReportsSeasonSixDataMoveWhilePendingAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-old-installer-move-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "updates"));
        File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.9"}""");
        File.WriteAllText(Path.Combine(save, "updates", "last.json"), """{"state":"done","message":"Updated to HNMO 1.0.9."}""");
        new WorldDataMoveState(WorldDataMoveState.Pending, 1, "1.0.9").Write(save);

        try
        {
            // Even when the hub check refuses (403 -> LastCheck.Kind == "refused"), a done update still tracks worldDataMove transitions.
            var handler = new StubHubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"forbidden"}""") }));
            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");

            var duringMove = await updater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(duringMove.State, Is.EqualTo("done"));
            Assert.That(duringMove.MessageKey, Is.EqualTo("updatedMovingWorldData"));
            Assert.That(duringMove.Message, Does.Contain("Season 6.3 data is still being moved"));

            new WorldDataMoveState(WorldDataMoveState.Done, 0, "1.0.9", WorldDataMoveTexts.Moved).Write(save);
            var afterDone = await updater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(afterDone.MessageKey, Is.EqualTo("updated"));
            Assert.That(afterDone.Message, Is.EqualTo("Updated to HNMO 1.0.9."));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void OldLayoutUpdatesToNewTidyLayoutAndRollsBackWithoutDoublingSave()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-tidy-old2new-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var dbDir = Path.Combine(save, "database");
        var updateFolder = Path.Combine(save, "updates", "1.1.0");
        var filesDir = Path.Combine(updateFolder, "files");
        var backupDir = Path.Combine(updateFolder, "backup");
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(Path.Combine(root, "Data", "packs"));
        Directory.CreateDirectory(Path.Combine(filesDir, "app", "launcher"));
        Directory.CreateDirectory(Path.Combine(filesDir, "app", "server"));
        Directory.CreateDirectory(backupDir);

        File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.9"}""");
        File.WriteAllText(Path.Combine(root, "manifest.json"), """{"version":"1.0.9","files":["HNMO.Launcher.exe","Data/packs/season6.hpk"]}""");
        File.WriteAllText(Path.Combine(root, "Start HNMO.bat"), "@echo off\r\n");
        File.WriteAllText(Path.Combine(root, "HNMO.Launcher.exe"), "old-launcher");
        File.WriteAllText(Path.Combine(root, "Data", "packs", "season6.hpk"), "v109-pack");
        File.WriteAllText(Path.Combine(dbDir, "db.bin"), "precious-save-data");

        var newManifestPath = Path.Combine(updateFolder, "manifest.json");

        try
        {
            Assert.That(HnmoUpdater.IsTidyLayout(root), Is.False);
            Assert.That(HnmoUpdater.ResolveDataDir(root), Is.EqualTo(save));

            List<UpdateFile> copies =
            [
                StageFile(filesDir, "HNMO Server.exe", "new-server-exe"),
                StageFile(filesDir, "app/version.json", """{"version":"1.1.0"}"""),
                StageFile(filesDir, "app/launcher/start-hidden.vbs", "WScript.Quit 0"),
                StageFile(filesDir, "app/server/game.exe", "new-game-exe"),
                StageFile(filesDir, "data/packs/season6.hpk", "v110-pack"),
            ];
            File.WriteAllText(newManifestPath, JsonSerializer.Serialize(new UpdateManifest("1.1.0", null, copies)));

            var plan = new UpdatePlan(
                root,
                "1.0.9",
                "1.1.0",
                filesDir,
                backupDir,
                copies,
                ["Start HNMO.bat", "HNMO.Launcher.exe", "version.json", "Data/packs/season6.hpk"],
                null,
                8080,
                8095,
                NewManifest: newManifestPath,
                SaveDir: save);

            UpdateApplier.ApplyFiles(plan, UpdateTrust.Embedded, _ => { }, keepJournal: true);

            Assert.That(HnmoUpdater.IsTidyLayout(root), Is.True);
            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo("1.1.0"));
            Assert.That(HnmoUpdater.ResolveDataDir(root), Is.EqualTo(save));
            Assert.That(File.Exists(Path.Combine(root, "HNMO Server.exe")), Is.True);
            Assert.That(File.Exists(Path.Combine(root, "app", "manifest.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(root, "manifest.json")), Is.False);
            Assert.That(File.Exists(Path.Combine(root, "Start HNMO.bat")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(root, "data", "packs", "season6.hpk")), Is.EqualTo("v110-pack"));
            Assert.That(File.ReadAllText(Path.Combine(dbDir, "db.bin")), Is.EqualTo("precious-save-data"));

            var rolledBack = UpdateApplier.RollBackFiles(root, updateFolder);
            Assert.That(rolledBack, Is.GreaterThan(0));
            Assert.That(HnmoUpdater.IsTidyLayout(root), Is.False);
            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo("1.0.9"));
            Assert.That(File.Exists(Path.Combine(root, "manifest.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(root, "Start HNMO.bat")), Is.True);
            Assert.That(File.Exists(Path.Combine(root, "HNMO Server.exe")), Is.False);
            Assert.That(File.Exists(Path.Combine(root, "app", "manifest.json")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(root, "Data", "packs", "season6.hpk")), Is.EqualTo("v109-pack"));
            Assert.That(File.ReadAllText(Path.Combine(dbDir, "db.bin")), Is.EqualTo("precious-save-data"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void NewTidyLayoutUpdatesToNewTidyLayoutAndRollsBackWithoutDoublingData()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-tidy-new2new-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "data");
        var pgData = Path.Combine(data, "pgdata");
        var updateFolder = Path.Combine(data, "updates", "1.1.1");
        var filesDir = Path.Combine(updateFolder, "files");
        var backupDir = Path.Combine(updateFolder, "backup");
        Directory.CreateDirectory(pgData);
        Directory.CreateDirectory(Path.Combine(root, "app", "server"));
        Directory.CreateDirectory(Path.Combine(filesDir, "app", "server"));
        Directory.CreateDirectory(backupDir);

        File.WriteAllText(Path.Combine(root, "HNMO Server.exe"), "v110-server-exe");
        File.WriteAllText(Path.Combine(root, "app", "version.json"), """{"version":"1.1.0"}""");
        File.WriteAllText(Path.Combine(root, "app", "manifest.json"), """{"version":"1.1.0","files":["HNMO Server.exe","app/version.json","app/server/game.exe"]}""");
        File.WriteAllText(Path.Combine(root, "app", "server", "game.exe"), "v110-game");
        File.WriteAllText(Path.Combine(pgData, "PG_VERSION"), "16");

        var newManifestPath = Path.Combine(updateFolder, "manifest.json");

        try
        {
            Assert.That(HnmoUpdater.IsTidyLayout(root), Is.True);
            Assert.That(HnmoUpdater.ResolveDataDir(root), Is.EqualTo(data));
            Assert.That(HnmoUpdater.SafePath(root, "save/database/db.bin"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/pgdata/PG_VERSION"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/backups/b.zip"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/updates/u.json"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/logs/app.log"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/config/c.json"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/hnmo-settings.json"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/host-setup-secret"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/database/worlds.db"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/custom-anything/file.bin"), Is.Null);
            Assert.That(HnmoUpdater.SafePath(root, "data/packs/season6.hpk"), Is.Not.Null);

            List<UpdateFile> copies =
            [
                StageFile(filesDir, "HNMO Server.exe", "v111-server-exe"),
                StageFile(filesDir, "app/version.json", """{"version":"1.1.1"}"""),
                StageFile(filesDir, "app/server/game.exe", "v111-game"),
            ];
            File.WriteAllText(newManifestPath, JsonSerializer.Serialize(new UpdateManifest("1.1.1", null, copies)));

            var plan = new UpdatePlan(
                root,
                "1.1.0",
                "1.1.1",
                filesDir,
                backupDir,
                copies,
                [],
                null,
                8080,
                8095,
                NewManifest: newManifestPath,
                SaveDir: data);

            UpdateApplier.ApplyFiles(plan, UpdateTrust.Embedded, _ => { }, keepJournal: true);

            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo("1.1.1"));
            Assert.That(File.ReadAllText(Path.Combine(root, "app", "manifest.json")), Does.Contain("\"1.1.1\""));
            Assert.That(File.ReadAllText(Path.Combine(root, "HNMO Server.exe")), Is.EqualTo("v111-server-exe"));
            Assert.That(File.ReadAllText(Path.Combine(root, "app", "server", "game.exe")), Is.EqualTo("v111-game"));
            Assert.That(File.ReadAllText(Path.Combine(pgData, "PG_VERSION")), Is.EqualTo("16"));
            Assert.That(Directory.Exists(Path.Combine(root, "save")), Is.False);

            var rolledBack = UpdateApplier.RollBackFiles(root, updateFolder);
            Assert.That(rolledBack, Is.GreaterThan(0));
            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo("1.1.0"));
            Assert.That(File.ReadAllText(Path.Combine(root, "app", "manifest.json")), Does.Contain("\"1.1.0\""));
            Assert.That(File.ReadAllText(Path.Combine(root, "HNMO Server.exe")), Is.EqualTo("v110-server-exe"));
            Assert.That(File.ReadAllText(Path.Combine(root, "app", "server", "game.exe")), Is.EqualTo("v110-game"));
            Assert.That(File.ReadAllText(Path.Combine(pgData, "PG_VERSION")), Is.EqualTo("16"));
            Assert.That(Directory.Exists(Path.Combine(root, "save")), Is.False);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void InterruptedMidUpdateInTidyLayoutRollsBackAtNextStartWithWorkingData()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-tidy-midstop-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "data");
        var pgData = Path.Combine(data, "pgdata");
        var updateFolder = Path.Combine(data, "updates", "1.1.1");
        var filesDir = Path.Combine(updateFolder, "files");
        var backupDir = Path.Combine(updateFolder, "backup");
        Directory.CreateDirectory(pgData);
        Directory.CreateDirectory(Path.Combine(root, "app", "server"));
        Directory.CreateDirectory(filesDir);
        Directory.CreateDirectory(backupDir);

        File.WriteAllText(Path.Combine(root, "HNMO Server.exe"), "v110-server-exe");
        File.WriteAllText(Path.Combine(root, "app", "version.json"), """{"version":"1.1.0"}""");
        File.WriteAllText(Path.Combine(root, "app", "manifest.json"), """{"version":"1.1.0","files":["HNMO Server.exe","app/version.json","app/server/game.exe"]}""");
        File.WriteAllText(Path.Combine(root, "app", "server", "game.exe"), "v110-game");
        File.WriteAllText(Path.Combine(pgData, "PG_VERSION"), "16");

        List<UpdateFile> copies =
        [
            StageFile(filesDir, "HNMO Server.exe", "v111-server-exe"),
            StageFile(filesDir, "app/version.json", """{"version":"1.1.1"}"""),
            StageFile(filesDir, "app/server/game.exe", "v111-game"),
        ];
        var newManifestPath = Path.Combine(updateFolder, "manifest.json");
        File.WriteAllText(newManifestPath, JsonSerializer.Serialize(new UpdateManifest("1.1.1", null, copies)));

        try
        {
            var plan = new UpdatePlan(
                root,
                "1.1.0",
                "1.1.1",
                filesDir,
                backupDir,
                copies,
                [],
                null,
                8080,
                8095,
                NewManifest: newManifestPath,
                SaveDir: data);

            File.WriteAllText(Path.Combine(updateFolder, "plan.json"), JsonSerializer.Serialize(plan));
            UpdateApplier.WriteVerifyMarker(updateFolder, UpdateApplier.VerifyMarker.For(plan, started: false));

            // Simulate process ending after replacing half the files (only HNMO Server.exe replaced).
            var serverTarget = Path.Combine(root, "HNMO Server.exe");
            var serverBackup = Path.Combine(backupDir, "HNMO Server.exe");
            File.Move(serverTarget, serverBackup);
            File.Copy(Path.Combine(filesDir, copies[0].Sha256), serverTarget);
            File.WriteAllText(
                Path.Combine(updateFolder, UpdateApplier.JournalFileName),
                JsonSerializer.Serialize(new { Target = serverTarget, Backup = serverBackup }) + "\n");

            var (kind, pendingFolder, _) = UpdateApplier.CheckPending(root);
            Assert.That(kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack));
            Assert.That(pendingFolder, Is.EqualTo(updateFolder));

            var rolledBack = UpdateApplier.RollBackFiles(root, updateFolder);
            Assert.That(rolledBack, Is.EqualTo(1));
            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo("1.1.0"));
            Assert.That(File.ReadAllText(Path.Combine(root, "HNMO Server.exe")), Is.EqualTo("v110-server-exe"));
            Assert.That(File.ReadAllText(Path.Combine(root, "app", "server", "game.exe")), Is.EqualTo("v110-game"));
            Assert.That(File.ReadAllText(Path.Combine(pgData, "PG_VERSION")), Is.EqualTo("16"));
            Assert.That(Directory.Exists(Path.Combine(root, "save")), Is.False);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void FreshOldLayoutWithGameDataFolderResolvesSaveAndUpdatesPacksOldToOld()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-old-gamedata-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var updateFolder = Path.Combine(save, "updates", "1.0.10");
        var filesDir = Path.Combine(updateFolder, "files");
        var backupDir = Path.Combine(updateFolder, "backup");
        Directory.CreateDirectory(Path.Combine(root, "Data", "packs"));
        Directory.CreateDirectory(Path.Combine(root, "Data", "Monsters"));
        Directory.CreateDirectory(filesDir);
        Directory.CreateDirectory(backupDir);

        File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.9"}""");
        File.WriteAllText(Path.Combine(root, "manifest.json"), """{"version":"1.0.9","files":["Data/packs/season6.hpk","Data/Monsters/MonsterSetBase.txt"]}""");
        File.WriteAllText(Path.Combine(root, "Start HNMO.bat"), "@echo off\r\n");
        File.WriteAllText(Path.Combine(root, "Data", "packs", "season6.hpk"), "v109-pack");
        File.WriteAllText(Path.Combine(root, "Data", "Monsters", "MonsterSetBase.txt"), "v109-monsters");

        try
        {
            // Fresh 1.0.9 folder without save/ yet must still resolve save/ (never Data/).
            Assert.That(HnmoUpdater.IsTidyLayout(root), Is.False);
            Assert.That(HnmoUpdater.ResolveDataDir(root), Is.EqualTo(save));
            Assert.That(HnmoUpdater.SafePath(root, "Data/packs/season6.hpk"), Is.Not.Null);
            Assert.That(HnmoUpdater.SafePath(root, "save/database/db.bin"), Is.Null);

            List<UpdateFile> copies =
            [
                StageFile(filesDir, "version.json", """{"version":"1.0.10"}"""),
                StageFile(filesDir, "Data/packs/season6.hpk", "v1010-pack"),
            ];
            var newManifestPath = Path.Combine(updateFolder, "manifest.json");
            File.WriteAllText(newManifestPath, JsonSerializer.Serialize(new UpdateManifest("1.0.10", null, copies)));

            var plan = new UpdatePlan(root, "1.0.9", "1.0.10", filesDir, backupDir, copies, [], null, 8080, 8095, NewManifest: newManifestPath, SaveDir: save);
            UpdateApplier.ApplyFiles(plan, UpdateTrust.Embedded, _ => { }, keepJournal: true);

            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo("1.0.10"));
            Assert.That(File.ReadAllText(Path.Combine(root, "Data", "packs", "season6.hpk")), Is.EqualTo("v1010-pack"));

            var rolledBack = UpdateApplier.RollBackFiles(root, updateFolder);
            Assert.That(rolledBack, Is.GreaterThan(0));
            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo("1.0.9"));
            Assert.That(File.ReadAllText(Path.Combine(root, "Data", "packs", "season6.hpk")), Is.EqualTo("v109-pack"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static UpdateFile StageFile(string stagingDir, string relativePath, string content)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);
        var sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        File.WriteAllBytes(Path.Combine(stagingDir, sha256), bytes);
        return new UpdateFile(relativePath, bytes.Length, sha256);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void RefreshFormat2Manifest(System.IO.Compression.ZipArchive zip)
    {
        zip.GetEntry(HNMO.Interfaces.ControlOperations.BackupContentsEntryName)?.Delete();
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)
                || entry.FullName.Equals(HNMO.Interfaces.ControlOperations.BackupContentsEntryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var stream = entry.Open();
            hashes[entry.FullName] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
        }

        using var manifestStream = zip.CreateEntry(HNMO.Interfaces.ControlOperations.BackupContentsEntryName).Open();
        System.Text.Json.JsonSerializer.Serialize(
            manifestStream,
            new HNMO.Interfaces.BackupContents(HNMO.Interfaces.BackupContents.CurrentFormatVersion, [], hashes));
    }

    [Test]
    public void ResolveRootFromWebBaseDirectoryHandlesFlatAndTidyLayouts()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-root-" + Guid.NewGuid().ToString("N"));
        var flatWeb = Path.Combine(root, "web");
        var tidyWeb = Path.Combine(root, "app", "web");
        Directory.CreateDirectory(flatWeb);
        Directory.CreateDirectory(tidyWeb);
        try
        {
            Assert.That(HnmoUpdater.ResolveRootFromWebBaseDirectory(flatWeb), Is.EqualTo(root));
            File.WriteAllText(Path.Combine(root, "app", "version.json"), """{"version":"1.1.0","build":"test"}""");
            Assert.That(HnmoUpdater.ResolveRootFromWebBaseDirectory(tidyWeb), Is.EqualTo(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void OldToTidyAndBackPreservesSaveAndFlipsLayout()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-roundtrip-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var stage110 = Path.Combine(root, "_stage110");
        var stage109 = Path.Combine(root, "_stage109");
        Directory.CreateDirectory(save);
        Directory.CreateDirectory(Path.Combine(root, "server"));
        Directory.CreateDirectory(stage110);
        Directory.CreateDirectory(stage109);

        try
        {
            File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.9","build":"test"}""");
            File.WriteAllText(Path.Combine(root, "manifest.json"), JsonSerializer.Serialize(new UpdateManifest("1.0.9", null, [
                new UpdateFile("server/game.exe", 7, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("v109-gm"u8)), true),
            ])));
            File.WriteAllText(Path.Combine(root, "server", "game.exe"), "v109-gm");
            File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), """{"ServerName":"KeepMe","WebPort":8080}""");

            // 1.0.9 -> tidy 1.1.0
            List<UpdateFile> tidyFiles =
            [
                StageFile(stage110, "HNMO Server.exe", "v110-exe"),
                StageFile(stage110, "app/server/game.exe", "v110-gm"),
                StageFile(stage110, "app/version.json", """{"version":"1.1.0","build":"test"}"""),
                StageFile(stage110, "data/packs/world1.hpk", "v110-pk"),
            ];
            var tidyManifest = Path.Combine(stage110, "manifest.json");
            File.WriteAllText(tidyManifest, JsonSerializer.Serialize(new UpdateManifest("1.1.0", null, tidyFiles)));

            var toTidy = new UpdatePlan(
                root, "1.0.9", "1.1.0", stage110, Path.Combine(save, "updates", "b1"),
                tidyFiles, ["server/game.exe", "version.json"], null, 8080, 8095,
                NewManifest: tidyManifest, SaveDir: save);
            UpdateApplier.ApplyFiles(toTidy, new UpdateTrust([]), _ => { });

            Assert.That(HnmoUpdater.IsTidyLayout(root), Is.True);
            Assert.That(HnmoUpdater.ResolveDataDir(root), Is.EqualTo(save));
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-settings.json")), Does.Contain("KeepMe"));
            Assert.That(File.Exists(Path.Combine(root, "app", "manifest.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(root, "manifest.json")), Is.False);

            // tidy 1.1.0 -> flat 1.0.9
            List<UpdateFile> flatFiles =
            [
                StageFile(stage109, "server/game.exe", "v109-gm"),
                StageFile(stage109, "version.json", """{"version":"1.0.9","build":"test"}"""),
            ];
            var flatManifest = Path.Combine(stage109, "manifest.json");
            File.WriteAllText(flatManifest, JsonSerializer.Serialize(new UpdateManifest("1.0.9", null, flatFiles)));

            var toFlat = new UpdatePlan(
                root, "1.1.0", "1.0.9", stage109, Path.Combine(save, "updates", "b2"),
                flatFiles, ["HNMO Server.exe", "app/server/game.exe", "app/version.json", "data/packs/world1.hpk"],
                null, 8080, 8095, NewManifest: flatManifest, SaveDir: save);
            UpdateApplier.ApplyFiles(toFlat, new UpdateTrust([]), _ => { });

            Assert.That(HnmoUpdater.IsTidyLayout(root), Is.False);
            Assert.That(File.Exists(Path.Combine(root, "app", "manifest.json")), Is.False);
            Assert.That(File.Exists(Path.Combine(root, "manifest.json")), Is.True);
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-settings.json")), Does.Contain("KeepMe"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class StubClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }
}
