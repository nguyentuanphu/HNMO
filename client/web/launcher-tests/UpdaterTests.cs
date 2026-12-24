// Unit tests of the updater's rules (bridge/Updater.cs): which version is newer, which files an update brings and
// takes away, and that a manifest can't reach outside the HNMO folder or into the save game.
using System;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
