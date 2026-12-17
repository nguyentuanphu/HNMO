// <copyright file="ClientLauncherFixHardeningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

/// <summary>
/// Failing-first regression and hardening tests covering hero banner procedural rendering,
/// RestartPending recovery non-blocking behavior, URI scheme staging protection,
/// HTTP Range resume with ETag validation, Play pak hash caching vs Repair full hashing,
/// and Classic 0.97d offline fallback + web play query strings.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public sealed class ClientLauncherFixHardeningTests
{
    /// <summary>
    /// Finding #1 (Must-Fix #7): Ensures no committed binary <c>hero.jpg</c> resource exists
    /// and the procedural hero banner renderer draws atmospheric MU artwork with zero exceptions.
    /// </summary>
    [Test]
    public void HeroBanner_NoCommittedHeroBinaryImage_AndProceduralArtworkRendersCleanly()
    {
        var launcherProjectDir = FindClientLauncherProjectDirectory();
        var heroJpgPath = Path.Combine(launcherProjectDir, "Resources", "hero.jpg");
        var csprojPath = Path.Combine(launcherProjectDir, "HNMO.ClientLauncher.csproj");

        Assert.That(File.Exists(heroJpgPath), Is.False, "Committed binary hero.jpg must be removed from Resources/.");
        Assert.That(
            File.ReadAllText(csprojPath),
            Does.Not.Contain("hero.jpg").IgnoreCase,
            "HNMO.ClientLauncher.csproj must not embed hero.jpg.");

        var resourceNames = typeof(MainForm).Assembly.GetManifestResourceNames();
        Assert.That(
            resourceNames.Any(n => n.EndsWith("hero.jpg", StringComparison.OrdinalIgnoreCase)),
            Is.False,
            "MainForm assembly must not contain embedded hero.jpg resource.");

        using var form = new MainForm();
        form.SetTestServers(new[]
        {
            new SavedServerEntry
            {
                ServerId = "hero-s1",
                Name = "Hero Procedural Realm",
                Host = "127.0.0.1",
                Port = 44406,
                Status = "online",
                ServerVersion = "1.0.8",
            },
        });
        form.CreateControl();

        var heroField = typeof(MainForm).GetField("_heroPanel", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(heroField, Is.Not.Null);
        var heroPanel = (Panel)heroField!.GetValue(form)!;
        Assert.That(heroPanel, Is.Not.Null);

        using var bmp = new Bitmap(Math.Max(640, heroPanel.Width), Math.Max(140, heroPanel.Height));
        Assert.DoesNotThrow(() => heroPanel.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height)));

        var distinctColors = new HashSet<int>();
        for (var y = 8; y < bmp.Height - 8; y += 8)
        {
            for (var x = 8; x < bmp.Width - 8; x += 12)
            {
                distinctColors.Add(bmp.GetPixel(x, y).ToArgb());
            }
        }

        Assert.That(distinctColors.Count, Is.GreaterThanOrEqualTo(12), "Procedural hero banner should draw atmospheric gradient/detail tones.");
    }

    /// <summary>
    /// Finding #2 (Should-Fix #1): Ensures <see cref="ClientUpdateTransactionStore.RecoverOnStartup"/>
    /// does not block for 5s or write a false <c>Failed</c> status when <c>RestartPending</c> has a live runner PID.
    /// </summary>
    [Test]
    public void RestartPending_RecoveryDoesNotFreezeFiveSecondsOrWriteFalseFailedStatus()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-restartpending-" + Guid.NewGuid().ToString("N"));
        var jobRoot = Path.Combine(dir, ".hnmo-update-staging", "tx-live-runner");
        var backupDir = Path.Combine(jobRoot, "backup");
        var versionBackupDir = Path.Combine(jobRoot, "backup-versions");
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(versionBackupDir);

        Process? sleeper = null;
        try
        {
            var targetFile = Path.Combine(dir, "Data", "patch.bin");
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
            File.WriteAllBytes(targetFile, "OLD-PAYLOAD"u8.ToArray());
            File.WriteAllBytes(Path.Combine(backupDir, "0000.bak"), "OLD-PAYLOAD"u8.ToArray());

            sleeper = StartSleeperProcess();
            var journal = new ClientUpdateJournal(
                ClientUpdateTransactionStore.JournalSchemaVersion,
                "tx-live-runner",
                dir,
                jobRoot,
                backupDir,
                versionBackupDir,
                PreviousVersion: "1.0.6",
                TargetVersion: "1.0.8",
                ManifestGenerationId: "gen-8",
                State: ClientUpdateState.RestartPending,
                Files: new[]
                {
                    new ClientUpdateJournalFile(
                        "Data/patch.bin",
                        Path.Combine(jobRoot, "files", "Data", "patch.bin"),
                        targetFile,
                        ExpectedSha256: Convert.ToHexString(SHA256.HashData("NEW-PAYLOAD"u8.ToArray())).ToLowerInvariant(),
                        ExpectedSize: 11,
                        BackupPath: Path.Combine(backupDir, "0000.bak"),
                        TargetExistedBefore: true,
                        AppliedToTarget: false,
                        RolledBack: false),
                },
                VersionBackups: Array.Empty<ClientVersionBackupEntry>(),
                RelaunchServerKey: "srv-1",
                RelaunchSeason: "classic",
                RunnerPid: sleeper.Id,
                LastError: null,
                UpdatedUtc: DateTimeOffset.UtcNow);
            ClientUpdateTransactionStore.WriteJournalAtomic(dir, journal);

            var sw = Stopwatch.StartNew();
            var result = ClientUpdateTransactionStore.RecoverOnStartup(dir);
            sw.Stop();

            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)), "Recovery must not freeze for 5s waiting on live RestartPending runner.");
            Assert.That(result.State, Is.EqualTo(ClientUpdateState.RestartPending));
            Assert.That(result.RecoveryRequired, Is.False);
            Assert.That(result.WasRolledBack, Is.False);
            Assert.That(ClientUpdateTransactionStore.TryReadJournal(dir), Is.Not.Null, "Active RestartPending journal must be preserved.");
            Assert.That(Directory.Exists(jobRoot), Is.True, "Active RestartPending staging directory must be preserved.");

            var lastStatusPath = Path.Combine(dir, ".hnmo-update-last.json");
            if (File.Exists(lastStatusPath))
            {
                Assert.That(File.ReadAllText(lastStatusPath), Does.Not.Contain("\"Failed\""));
            }
        }
        finally
        {
            KillProcessSafely(sleeper);
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Finding #3 (Should-Fix #2): Ensures <see cref="UriSchemeRegistrar.RegisterPerUser(string)"/> ignores
    /// paths inside update staging / runner directories so <c>hnmo://</c> stays registered to the real launcher.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void UriSchemeRegistrar_DoesNotRegisterStagingRunnerPath()
    {
        var snapshot = CaptureProtocolRegistrySnapshot();
        try
        {
            var sampleRoot = Path.Combine(Path.GetTempPath(), "hnmo-protocol-sample");
            var realLauncherExe = Path.Combine(sampleRoot, "HNMO.exe");
            UriSchemeRegistrar.RegisterPerUser(realLauncherExe);

            var stagingRunnerExe = Path.Combine(sampleRoot, ".hnmo-update-staging", "job123", "runner", "HNMO.exe");
            UriSchemeRegistrar.RegisterPerUser(stagingRunnerExe);

            using var cmdKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{UriSchemeRegistrar.Scheme}\shell\open\command");
            var registeredCommand = cmdKey?.GetValue(string.Empty) as string;

            Assert.That(registeredCommand, Is.Not.Null);
            Assert.That(
                registeredCommand!,
                Does.Not.Contain(".hnmo-update-staging").IgnoreCase,
                "hnmo:// must never be registered to the temporary update-staging runner path.");
            Assert.That(registeredCommand, Does.Contain(realLauncherExe).IgnoreCase);
        }
        finally
        {
            RestoreProtocolRegistrySnapshot(snapshot);
        }
    }

    /// <summary>
    /// Finding #4 (Should-Fix #3): Ensures interrupted file downloads resume cleanly via HTTP <c>Range</c>
    /// and <c>If-Range</c> ETag verification, producing exact SHA-256 verified payloads.
    /// </summary>
    /// <returns>A task representing the asynchronous test operation.</returns>
    [Test]
    public async Task ApplyUpdate_ResumesInterruptedDownloadViaHttpRangeAndETagVerificationAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-range-resume-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
            File.WriteAllBytes(Path.Combine(dir, "Data", "world.pak"), "OLD-WORLD"u8.ToArray());

            var payload = new byte[262144];
            new Random(42).NextBytes(payload);
            var payloadSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            var splitOffset = 100000;
            const string ETagValue = "\"world-pak-v8\"";

            var observedRanges = new List<string?>();
            var observedIfRanges = new List<string?>();
            var requestIndex = 0;

            using var http = new HttpClient(new StubHandler(req =>
            {
                requestIndex++;
                var rangeHeader = req.Headers.Range?.ToString();
                var ifRangeHeader = req.Headers.IfRange?.ToString();
                observedRanges.Add(rangeHeader);
                observedIfRanges.Add(ifRangeHeader);

                if (requestIndex == 1 && rangeHeader is null)
                {
                    var interrupted = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StreamContent(new FailingAfterOffsetStream(payload, splitOffset)),
                    };
                    interrupted.Headers.ETag = new EntityTagHeaderValue(ETagValue);
                    interrupted.Headers.AcceptRanges.Add("bytes");
                    interrupted.Content.Headers.ContentLength = payload.Length;
                    return interrupted;
                }

                if (req.Headers.Range is { } rng && rng.Ranges.FirstOrDefault() is { From: { } from } && from > 0)
                {
                    var remaining = payload.AsSpan((int)from).ToArray();
                    var partial = new HttpResponseMessage(HttpStatusCode.PartialContent)
                    {
                        Content = new ByteArrayContent(remaining),
                    };
                    partial.Headers.ETag = new EntityTagHeaderValue(ETagValue);
                    partial.Headers.AcceptRanges.Add("bytes");
                    partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, payload.Length - 1, payload.Length);
                    partial.Content.Headers.ContentLength = remaining.Length;
                    return partial;
                }

                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }));

            var manifest = new ClientUpdateManifest(
                "1.0.8",
                MinVersion: null,
                ForceUpdate: false,
                BrandName: null,
                Files: new[]
                {
                    new ClientManifestFile("Data/world.pak", payloadSha, payload.Length),
                },
                GenerationId: "gen-range");
            var plan = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false);

            var apply = await ClientHostUpdater.ApplyUpdateAsync(http, "https://cdn.hnmo.test", dir, manifest, plan, progress: null).ConfigureAwait(false);

            Assert.That(apply.RestartRequired, Is.False);
            Assert.That(observedRanges, Has.Some.EqualTo($"bytes={splitOffset}-"), "Resume request must send exact Range: bytes=<offset>- header.");
            Assert.That(observedIfRanges, Has.Some.EqualTo(ETagValue), "Resume request should include If-Range ETag validator.");
            Assert.That(File.ReadAllBytes(Path.Combine(dir, "Data", "world.pak")), Is.EqualTo(payload));
            Assert.That(Directory.GetFiles(dir, "*.part", SearchOption.AllDirectories), Is.Empty);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Finding #5 (Should-Fix #4): Ensures Play update planning caches file SHA-256 hashes by
    /// <c>(file size, LastWriteTimeUtc)</c> instead of re-reading multi-GB <c>.pak</c> files on every click,
    /// while invalidating when file timestamp or content size changes.
    /// </summary>
    [Test]
    public void PlanUpdate_CachesPakHashBySizeAndTimestamp_WithoutRehashingUnchangedFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-hash-cache-" + Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(dir, "Data");
        Directory.CreateDirectory(dataDir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.8");
            var pakPath = Path.Combine(dataDir, "hnmo.pak");
            var pakBytes = new byte[131072];
            new Random(77).NextBytes(pakBytes);
            File.WriteAllBytes(pakPath, pakBytes);
            var pakSha = Convert.ToHexString(SHA256.HashData(pakBytes)).ToLowerInvariant();

            var manifest = new ClientUpdateManifest(
                "1.0.8",
                MinVersion: null,
                ForceUpdate: false,
                BrandName: null,
                Files: new[]
                {
                    new ClientManifestFile("Data/hnmo.pak", pakSha, pakBytes.Length),
                });

            // Warm hash cache on initial plan.
            var firstPlan = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false);
            Assert.That(firstPlan.UpdateAvailable, Is.False);

            // Lock Data/hnmo.pak exclusively: a second Play check on unchanged (size, LastWriteTimeUtc)
            // must use cached metadata and NOT open/re-hash the file on disk.
            using (var exclusiveLock = new FileStream(pakPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                ClientUpdatePlan? secondPlan = null;
                Assert.DoesNotThrow(
                    () => secondPlan = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false),
                    "Second Play check must reuse cached hash without opening/re-hashing unchanged pak.");
                Assert.That(secondPlan!.UpdateAvailable, Is.False);
            }

            // Mutate contents preserving exact file length, and bump timestamp -> cache must invalidate & re-hash.
            var mutated = (byte[])pakBytes.Clone();
            mutated[123] ^= 0xFF;
            File.WriteAllBytes(pakPath, mutated);
            File.SetLastWriteTimeUtc(pakPath, DateTime.UtcNow.AddMinutes(5));

            var invalidatedPlan = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false);
            Assert.That(invalidatedPlan.UpdateAvailable, Is.True);
            Assert.That(invalidatedPlan.FilesToDownload.Select(f => f.Path), Contains.Item("Data/hnmo.pak"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Finding #7 (Classic 0.97d offline fallback): Ensures offline server fallback season chips
    /// include <c>classic</c> (<c>Classic 0.97d</c>) and select a previously chosen <c>classic</c> realm cleanly.
    /// </summary>
    [Test]
    public void MainForm_OfflineFallbackIncludesClassic097d_AndSelectsSavedClassicSeason()
    {
        using var form = new MainForm();
        form.SetTestServers(new[]
        {
            new SavedServerEntry
            {
                ServerId = "classic-offline",
                Name = "Offline Classic Realm",
                Host = "127.0.0.1",
                Port = 44406,
                WebsiteUrl = "https://play.hnmo.test",
                Status = "offline",
                SelectedSeason = "classic",
                Seasons = new List<ServerSeasonOption>(),
            },
        });
        form.CreateControl();

        var chipsField = typeof(MainForm).GetField("_realmChipsPanel", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(chipsField, Is.Not.Null);
        var panel = (FlowLayoutPanel)chipsField!.GetValue(form)!;
        var chips = panel.Controls.OfType<Button>().ToList();
        var seasonIds = chips.Select(b => (b.Tag as ServerSeasonOption)?.Id).ToList();

        Assert.That(seasonIds, Contains.Item("s6"));
        Assert.That(seasonIds, Contains.Item("s9"));
        Assert.That(seasonIds, Contains.Item("classic"), "Offline fallback realm chips must include Classic 0.97d ('classic').");

        var classicChip = chips.Single(b => string.Equals((b.Tag as ServerSeasonOption)?.Id, "classic", StringComparison.OrdinalIgnoreCase));
        Assert.That(classicChip.Text, Does.Contain("0.97d"));
        Assert.That(classicChip.ForeColor, Is.EqualTo(Color.FromArgb(241, 198, 126)), "Saved 'classic' season must appear highlighted when selected offline.");

        var fallback = MainForm.BuildOfflineFallbackSeasons(44406);
        Assert.That(fallback.Single(x => x.Id == "classic").Port, Is.EqualTo(44706));
        Assert.That(
            MainForm.BuildPlayInBrowserUrl("https://play.hnmo.test", "classic"),
            Is.EqualTo("https://play.hnmo.test/account.html?from=launcher&season=classic#play"));

        string? navigatedUrl = null;
        form.OpenUrlHookForTests = url => navigatedUrl = url;
        form.SetTestServers(new[]
        {
            new SavedServerEntry
            {
                ServerId = "classic-online-no-list",
                Name = "Online No Seasons",
                Host = "127.0.0.1",
                Port = 44406,
                WebsiteUrl = "https://play.hnmo.test",
                Status = "online",
                SelectedSeason = "classic",
                Seasons = new List<ServerSeasonOption>(),
            },
        });
        var playWebField = typeof(MainForm).GetField("_playInBrowserButton", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(playWebField, Is.Not.Null);
        var playWebBtn = (Button)playWebField!.GetValue(form)!;
        Assert.That(playWebBtn.Enabled, Is.True);
        var clickHandler = typeof(MainForm).GetMethod("PlayInBrowserButtonClick", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(clickHandler, Is.Not.Null);
        clickHandler!.Invoke(form, new object?[] { playWebBtn, EventArgs.Empty });
        Assert.That(navigatedUrl, Is.EqualTo("https://play.hnmo.test/account.html?from=launcher&season=classic#play"));

        // Ensure HeroBannerRenderer also handles tiny edge rectangles gracefully without exceptions.
        using var edgeBmp = new Bitmap(8, 8);
        using var edgeGraphics = Graphics.FromImage(edgeBmp);
        Assert.DoesNotThrow(() => HeroBannerRenderer.Paint(edgeGraphics, Rectangle.Empty, Color.Gray));
        Assert.DoesNotThrow(() => HeroBannerRenderer.Paint(edgeGraphics, new Rectangle(0, 0, 1, 1), Color.Gray));
    }

    /// <summary>
    /// Verifies <see cref="PakRepairAndUpdater.RepairAndVerifyAsync"/> bypasses the hash cache
    /// and forces a full SHA-256 plan check when repairing client files.
    /// </summary>
    /// <returns>A task representing the asynchronous test operation.</returns>
    [Test]
    [NonParallelizable]
    public async Task PlanUpdate_RepairMode_BypassesHashCache_AndRecomputesSha256Async()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-repair-bypass-" + Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(dir, "Data");
        Directory.CreateDirectory(dataDir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.8");
            var pakPath = Path.Combine(dataDir, "hnmo.pak");
            var pakBytes = "VALID-PAK-BYTES-FOR-CACHE-TEST"u8.ToArray();
            File.WriteAllBytes(pakPath, pakBytes);
            var pakSha = Convert.ToHexString(SHA256.HashData(pakBytes)).ToLowerInvariant();
            var manifest = new ClientUpdateManifest(
                "1.0.8",
                MinVersion: null,
                ForceUpdate: false,
                BrandName: null,
                Files: new[] { new ClientManifestFile("Data/hnmo.pak", pakSha, pakBytes.Length) });

            var hashedTargets = new List<string>();
            ClientHostUpdater.OnFileHashedForTests = path => hashedTargets.Add(path);

            // First Play check hashes once.
            _ = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false, bypassHashCache: false);
            Assert.That(hashedTargets, Has.Count.EqualTo(1));

            // Second Play check hits cache -> zero additional disk hashes.
            _ = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false, bypassHashCache: false);
            Assert.That(hashedTargets, Has.Count.EqualTo(1));

            // Repair mode bypasses cache -> forces full re-hash!
            _ = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false, bypassHashCache: true);
            Assert.That(hashedTargets, Has.Count.EqualTo(2));

            // End-to-end RepairAndVerifyAsync also forces full re-hash via PlanUpdate(..., bypassHashCache: true).
            File.WriteAllText(Path.Combine(dir, "HNMO-game.exe"), "ok");
            File.WriteAllBytes(Path.Combine(dataDir, "hnmo.pak.manifest.json"), "{}"u8.ToArray());
            File.WriteAllBytes(Path.Combine(dataDir, "hnmo.pak.manifest.json.sig"), new byte[64]);
            var (keys, pubPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
            var manifestJson = JsonSerializer.SerializeToUtf8Bytes(manifest);
            var manifestSig = ClientUpdaterHardeningTests.SignJsonDetached(
                keys,
                pubPem,
                manifestJson);
            using var repairHttp = new HttpClient(new StubHandler(req =>
            {
                var p = req.RequestUri!.AbsolutePath;
                if (p.EndsWith("latest.json", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                if (p.EndsWith("/manifest.json", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(manifestJson),
                    };
                }

                if (p.EndsWith("/manifest.json.sig", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(manifestSig),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));

            _ = await PakRepairAndUpdater.RepairAndVerifyAsync(
                repairHttp,
                "https://srv.hnmo.test",
                hubLatestJsonUrl: null,
                dir,
                "en",
                progress: null,
                allowRunnerHandoff: false,
                trustedPublicKeysPem: new[] { pubPem }).ConfigureAwait(false);
            Assert.That(hashedTargets, Has.Count.EqualTo(3), "RepairAndVerifyAsync must bypass hash cache and re-hash manifest targets.");
        }
        finally
        {
            ClientHostUpdater.OnFileHashedForTests = null;
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies HTTP <c>Range</c> negative controls (ETag mismatch restarts cleanly; malformed
    /// <c>Content-Range</c> is rejected) and <see cref="Program.ShouldRegisterProtocolForArgs"/> filtering.
    /// </summary>
    /// <returns>A task representing the asynchronous test operation.</returns>
    [Test]
    public async Task StreamDownloadAndProtocolGuards_HandleNegativeControlsCleanlyAsync()
    {
        // Protocol guards: runner CLI switches, dotnet host, and staging folders never register.
        var sampleRoot = Path.Combine(Path.GetTempPath(), "hnmo-protocol-guards");
        var realExe = Path.Combine(sampleRoot, "HNMO.exe");
        var stagingExe = Path.Combine(sampleRoot, ".hnmo-update-staging", "job", "runner", "HNMO.exe");
        var dotnetExe = Path.Combine(sampleRoot, "dotnet", "dotnet.exe");
        Assert.That(Program.ShouldRegisterProtocolForArgs(new[] { "--apply-client-update", "plan.json" }, realExe), Is.False);
        Assert.That(Program.ShouldRegisterProtocolForArgs(new[] { "--screenshot-dir", "shots" }, realExe), Is.False);
        Assert.That(Program.ShouldRegisterProtocolForArgs(Array.Empty<string>(), stagingExe), Is.False);
        Assert.That(Program.ShouldRegisterProtocolForArgs(Array.Empty<string>(), dotnetExe), Is.False);
        Assert.That(Program.ShouldRegisterProtocolForArgs(Array.Empty<string>(), realExe), Is.True);

        var testClassesSubKey = $@"Software\HNMO-ProtocolTest-{Guid.NewGuid():N}";
        try
        {
            Assert.That(UriSchemeRegistrar.RegisterPerUser(realExe, Registry.CurrentUser, testClassesSubKey), Is.True);
            Assert.That(
                UriSchemeRegistrar.RegisterPerUser(
                    Path.Combine(sampleRoot, ".hnmo-update-staging", "tx", "runner", "HNMO.exe"),
                    Registry.CurrentUser,
                    testClassesSubKey),
                Is.False);

            using var cmdKey = Registry.CurrentUser.OpenSubKey($@"{testClassesSubKey}\{UriSchemeRegistrar.Scheme}\shell\open\command");
            Assert.That(cmdKey?.GetValue(string.Empty) as string, Does.Contain(realExe).IgnoreCase);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testClassesSubKey, throwOnMissingSubKey: false);
        }

        // Negative Range controls: ETag mismatch triggers full restart; mismatched Content-Range rejects payload.
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-range-neg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var fullPayload = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"u8.ToArray();
            var fullSha = Convert.ToHexString(SHA256.HashData(fullPayload)).ToLowerInvariant();
            var staged1 = Path.Combine(dir, "etag-restart.bin");
            var part1 = staged1 + ".part";
            var meta1 = staged1 + ".part.meta.json";
            File.WriteAllBytes(part1, fullPayload.AsSpan(0, 10).ToArray());
            File.WriteAllText(
                meta1,
                JsonSerializer.Serialize(new
                {
                    url = "https://cdn.hnmo.test/etag-restart.bin",
                    expectedSize = fullPayload.Length,
                    expectedSha256 = fullSha,
                    etag = "\"old-etag\"",
                    lastModified = (string?)null,
                }));

            // Server sends 200 OK full body because If-Range didn't match -> restarts cleanly and matches full SHA-256.
            using var restartHttp = new HttpClient(new StubHandler(req =>
            {
                Assert.That(req.Headers.IfRange?.EntityTag?.Tag, Is.EqualTo("\"old-etag\""));
                var ok = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(fullPayload),
                };
                ok.Headers.ETag = new EntityTagHeaderValue("\"new-etag\"");
                ok.Content.Headers.ContentLength = fullPayload.Length;
                return ok;
            }));
            await ClientHostUpdater.StreamDownloadAndVerifyAsync(
                restartHttp,
                "https://cdn.hnmo.test/etag-restart.bin",
                staged1,
                fullSha,
                fullPayload.Length,
                CancellationToken.None).ConfigureAwait(false);
            Assert.That(File.ReadAllBytes(staged1), Is.EqualTo(fullPayload));

            // Bad Content-Range on 206 -> throws InvalidDataException cleanly.
            var staged2 = Path.Combine(dir, "bad-range.bin");
            File.WriteAllBytes(staged2 + ".part", fullPayload.AsSpan(0, 10).ToArray());
            using var badRangeHttp = new HttpClient(new StubHandler(_ =>
            {
                var res = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(fullPayload.AsSpan(10).ToArray()),
                };
                res.Content.Headers.ContentRange = new ContentRangeHeaderValue(5, fullPayload.Length - 1, fullPayload.Length);
                return res;
            }));
            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ClientHostUpdater.StreamDownloadAndVerifyAsync(
                    badRangeHttp,
                    "https://cdn.hnmo.test/bad-range.bin",
                    staged2,
                    fullSha,
                    fullPayload.Length,
                    CancellationToken.None).ConfigureAwait(false));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Finding L1(a): Ensures <see cref="ClientUpdateTransactionStore.RecoverOnStartup"/> rejects a reused OS PID
    /// (mismatched process name / start time or stale post-reboot journal) instead of staying stuck in
    /// <see cref="ClientUpdateState.RestartPending"/> forever.
    /// </summary>
    [Test]
    public void L1_RestartPending_ReusedPidDoesNotReturnRestartPendingForever()
    {
        // Case 1: Live PID whose process name & start time mismatch recorded runner metadata -> rollback instead of RestartPending.
        var dir1 = Path.Combine(Path.GetTempPath(), "hnmo-l1-pid1-" + Guid.NewGuid().ToString("N"));
        Process? sleeper = null;
        try
        {
            sleeper = StartSleeperProcess();
            var targetFile = SetupRestartPendingFixture(dir1, "tx-reused-meta", sleeper.Id, "HNMO", DateTimeOffset.UtcNow.AddHours(-2).UtcTicks, DateTimeOffset.UtcNow);

            var recovery1 = ClientUpdateTransactionStore.RecoverOnStartup(dir1);

            Assert.That(recovery1.State, Is.Not.EqualTo(ClientUpdateState.RestartPending), "Reused PID with mismatched runner name/start time must not stay RestartPending.");
            Assert.That(recovery1.State, Is.EqualTo(ClientUpdateState.Failed));
            Assert.That(recovery1.WasRolledBack, Is.True);
            Assert.That(recovery1.EffectiveVersion, Is.EqualTo("1.0.6"));
            Assert.That(File.ReadAllBytes(targetFile), Is.EqualTo("OLD-PAYLOAD"u8.ToArray()));

            // Case 2: Legacy RestartPending journal written hours ago before reboot/power loss (no runner name/start ticks), now reused PID started recently -> rollback.
            var dir2 = Path.Combine(Path.GetTempPath(), "hnmo-l1-pid2-" + Guid.NewGuid().ToString("N"));
            try
            {
                var targetFile2 = SetupRestartPendingFixture(dir2, "tx-reused-stale", sleeper.Id, null, null, DateTimeOffset.UtcNow.AddHours(-2));
                var recovery2 = ClientUpdateTransactionStore.RecoverOnStartup(dir2);

                Assert.That(recovery2.State, Is.Not.EqualTo(ClientUpdateState.RestartPending), "Reused PID on stale RestartPending journal must not stay RestartPending.");
                Assert.That(recovery2.State, Is.EqualTo(ClientUpdateState.Failed));
                Assert.That(recovery2.WasRolledBack, Is.True);
                Assert.That(File.ReadAllBytes(targetFile2), Is.EqualTo("OLD-PAYLOAD"u8.ToArray()));
            }
            finally
            {
                if (Directory.Exists(dir2))
                {
                    Directory.Delete(dir2, recursive: true);
                }
            }
        }
        finally
        {
            KillProcessSafely(sleeper);
            try
            {
                if (Directory.Exists(dir1))
                {
                    Directory.Delete(dir1, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Finding L1(b): Ensures <c>dl-cache</c> <c>.resume</c>/<c>.meta.json</c>/<c>.tmp</c> files are pruned when
    /// stale/orphaned, when exceeding max cache entry cap, and when an update finishes committing.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Test]
    public async Task L1_DownloadResumeCache_PrunesStaleExcessAndCompletedEntriesAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-l1-dlcache-" + Guid.NewGuid().ToString("N"));
        var cacheDir = Path.Combine(dir, ClientUpdateTransactionStore.StagingFolderName, "dl-cache");
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        Directory.CreateDirectory(cacheDir);

        try
        {
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.7");

            var staleResume = Path.Combine(cacheDir, "stale-old.resume");
            var staleMeta = Path.Combine(cacheDir, "stale-old.meta.json");
            var orphanTmp = Path.Combine(cacheDir, "orphan.resume.tmp");
            File.WriteAllBytes(staleResume, new byte[64]);
            File.WriteAllText(staleMeta, "{}");
            File.WriteAllBytes(orphanTmp, new byte[32]);
            var staleTime = DateTime.UtcNow.AddDays(-10);
            File.SetLastWriteTimeUtc(staleResume, staleTime);
            File.SetLastWriteTimeUtc(staleMeta, staleTime);

            for (var i = 0; i < 10; i++)
            {
                var r = Path.Combine(cacheDir, $"entry-{i:D2}.resume");
                var m = Path.Combine(cacheDir, $"entry-{i:D2}.meta.json");
                File.WriteAllBytes(r, new byte[32]);
                File.WriteAllText(m, "{}");
                var ts = DateTime.UtcNow.AddHours(-(10 - i));
                File.SetLastWriteTimeUtc(r, ts);
                File.SetLastWriteTimeUtc(m, ts);
            }

            ClientUpdateTransactionStore.CleanupCompletedJobFolders(dir, preserveJobRoot: null);

            Assert.That(File.Exists(staleResume), Is.False, "Stale >7d .resume file must be pruned.");
            Assert.That(File.Exists(staleMeta), Is.False, "Stale >7d .meta.json file must be pruned.");
            Assert.That(File.Exists(orphanTmp), Is.False, "Orphan .tmp file in dl-cache must be pruned.");

            var remainingResume = Directory.GetFiles(cacheDir, "*.resume")
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert.That(remainingResume.Length, Is.LessThanOrEqualTo(8), "dl-cache should enforce max entry limit.");
            Assert.That(remainingResume, Does.Not.Contain("entry-00.resume"));
            Assert.That(remainingResume, Does.Not.Contain("entry-01.resume"));
            Assert.That(remainingResume, Does.Contain("entry-09.resume"));

            // Completing an update should also clear completed/abandoned dl-cache resume entries.
            var payload = "COMPLETE-UPDATE-L1"u8.ToArray();
            var sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            }));
            var manifest = new ClientUpdateManifest(
                "1.0.8",
                MinVersion: null,
                ForceUpdate: false,
                BrandName: null,
                Files: new[] { new ClientManifestFile("Data/l1.pak", sha, payload.Length) },
                GenerationId: "gen-l1-clear");
            var plan = ClientHostUpdater.PlanUpdate(manifest, dir, localVersion: null, allowDowngrade: false);
            var apply = await ClientHostUpdater.ApplyUpdateAsync(http, "https://cdn.hnmo.test", dir, manifest, plan, progress: null).ConfigureAwait(false);
            Assert.That(apply.RestartRequired, Is.False);

            var afterUpdateResume = Directory.Exists(cacheDir) ? Directory.GetFiles(cacheDir, "*.resume") : Array.Empty<string>();
            Assert.That(afterUpdateResume, Is.Empty, "Completed update commit must prune remaining dl-cache .resume files.");
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Ensures <see cref="ClientHostUpdater.PruneDownloadResumeCache"/> (both normal TTL/cap pruning and
    /// <c>clearAll: true</c>) refuses Windows junctions/reparse points in <c>.hnmo-update-staging</c> or
    /// <c>dl-cache</c> and never deletes files inside external junction targets.
    /// </summary>
    [Test]
    public void PruneDownloadResumeCache_JunctionOrReparsePointInStagingOrCache_DoesNotDeleteTargetFiles()
    {
        // Case 1: dl-cache itself is an NTFS junction pointing to an outside directory.
        var dir1 = Path.Combine(Path.GetTempPath(), "hnmo-junc-cache-" + Guid.NewGuid().ToString("N"));
        var outsideTarget1 = Path.Combine(Path.GetTempPath(), "hnmo-junc-out1-" + Guid.NewGuid().ToString("N"));
        var stagingDir1 = Path.Combine(dir1, ClientUpdateTransactionStore.StagingFolderName);
        var cacheJunction = Path.Combine(stagingDir1, "dl-cache");
        Directory.CreateDirectory(stagingDir1);
        Directory.CreateDirectory(outsideTarget1);

        // Case 2: .hnmo-update-staging itself is an NTFS junction pointing to an outside directory containing dl-cache.
        var dir2 = Path.Combine(Path.GetTempPath(), "hnmo-junc-stg-" + Guid.NewGuid().ToString("N"));
        var outsideTarget2 = Path.Combine(Path.GetTempPath(), "hnmo-junc-out2-" + Guid.NewGuid().ToString("N"));
        var stagingJunction = Path.Combine(dir2, ClientUpdateTransactionStore.StagingFolderName);
        var nestedCacheTarget = Path.Combine(outsideTarget2, "dl-cache");
        Directory.CreateDirectory(dir2);
        Directory.CreateDirectory(nestedCacheTarget);

        try
        {
            var victimResume = Path.Combine(outsideTarget1, "victim.resume");
            var victimMeta = Path.Combine(outsideTarget1, "victim.meta.json");
            var victimTmp = Path.Combine(outsideTarget1, "victim.tmp");
            var importantFile = Path.Combine(outsideTarget1, "important.txt");
            File.WriteAllBytes(victimResume, "KEEP-RESUME"u8.ToArray());
            File.WriteAllText(victimMeta, "{}");
            File.WriteAllBytes(victimTmp, "KEEP-TMP"u8.ToArray());
            File.WriteAllText(importantFile, "OUTSIDE-SECRET");
            File.SetLastWriteTimeUtc(victimResume, DateTime.UtcNow.AddDays(-10));
            File.SetLastWriteTimeUtc(victimMeta, DateTime.UtcNow.AddDays(-10));
            File.SetLastWriteTimeUtc(importantFile, DateTime.UtcNow.AddDays(-10));

            CreateNtfsJunction(cacheJunction, outsideTarget1);

            var warnings1 = new List<string>();
            using (var listener = new CapturingWarningTraceListener(warnings1))
            {
                Trace.Listeners.Add(listener);
                try
                {
                    ClientHostUpdater.PruneDownloadResumeCache(dir1, maxAge: TimeSpan.FromDays(1), maxEntries: 0, clearAll: false);
                    ClientHostUpdater.PruneDownloadResumeCache(dir1, clearAll: true);
                }
                finally
                {
                    Trace.Listeners.Remove(listener);
                }
            }

            Assert.That(File.Exists(victimResume), Is.True, "Normal/clearAll pruning must NOT delete .resume through dl-cache junction.");
            Assert.That(File.Exists(victimMeta), Is.True, "Normal/clearAll pruning must NOT delete .meta.json through dl-cache junction.");
            Assert.That(File.Exists(victimTmp), Is.True, "Normal/clearAll pruning must NOT delete .tmp through dl-cache junction.");
            Assert.That(File.Exists(importantFile), Is.True, "clearAll pruning must NOT delete arbitrary outside files through dl-cache junction.");
            Assert.That(warnings1, Has.Some.Contains("reparse").IgnoreCase);

            var nestedResume = Path.Combine(nestedCacheTarget, "nested.resume");
            var nestedTmp = Path.Combine(nestedCacheTarget, "nested.tmp");
            File.WriteAllBytes(nestedResume, "KEEP-NESTED"u8.ToArray());
            File.WriteAllBytes(nestedTmp, "KEEP-NESTED-TMP"u8.ToArray());
            CreateNtfsJunction(stagingJunction, outsideTarget2);

            var warnings2 = new List<string>();
            using (var listener = new CapturingWarningTraceListener(warnings2))
            {
                Trace.Listeners.Add(listener);
                try
                {
                    ClientHostUpdater.PruneDownloadResumeCache(dir2, maxAge: TimeSpan.FromDays(1), maxEntries: 0, clearAll: false);
                    ClientHostUpdater.PruneDownloadResumeCache(dir2, clearAll: true);
                }
                finally
                {
                    Trace.Listeners.Remove(listener);
                }
            }

            Assert.That(File.Exists(nestedResume), Is.True, "Pruning must NOT traverse when .hnmo-update-staging itself is a junction.");
            Assert.That(File.Exists(nestedTmp), Is.True, "Pruning must NOT delete .tmp when .hnmo-update-staging itself is a junction.");
            Assert.That(warnings2, Has.Some.Contains("reparse").IgnoreCase);
        }
        finally
        {
            if (Directory.Exists(cacheJunction))
            {
                Directory.Delete(cacheJunction, recursive: false);
            }

            if (Directory.Exists(stagingJunction))
            {
                Directory.Delete(stagingJunction, recursive: false);
            }

            if (Directory.Exists(dir1))
            {
                Directory.Delete(dir1, recursive: true);
            }

            if (Directory.Exists(outsideTarget1))
            {
                Directory.Delete(outsideTarget1, recursive: true);
            }

            if (Directory.Exists(dir2))
            {
                Directory.Delete(dir2, recursive: true);
            }

            if (Directory.Exists(outsideTarget2))
            {
                Directory.Delete(outsideTarget2, recursive: true);
            }
        }
    }

    private static void CreateNtfsJunction(string junctionDir, string targetDir)
    {
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{targetDir}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("Failed to launch cmd.exe mklink /J.");
        mklink.WaitForExit(5000);
        Assert.That(mklink.ExitCode, Is.EqualTo(0), $"mklink /J failed for {junctionDir} -> {targetDir}");
    }

    private sealed class CapturingWarningTraceListener(List<string> messages) : TraceListener
    {
        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                messages.Add(message);
            }
        }

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }
    }

    private static string SetupRestartPendingFixture(
        string dir,
        string txId,
        int runnerPid,
        string? runnerProcessName,
        long? runnerStartTimeUtcTicks,
        DateTimeOffset updatedUtc)
    {
        var jobRoot = Path.Combine(dir, ClientUpdateTransactionStore.StagingFolderName, txId);
        var backupDir = Path.Combine(jobRoot, "backup");
        var versionBackupDir = Path.Combine(jobRoot, "backup-versions");
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(versionBackupDir);

        var targetFile = Path.Combine(dir, "Data", "patch.bin");
        File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
        File.WriteAllBytes(targetFile, "CORRUPT-NEW"u8.ToArray());
        var backupPath = Path.Combine(backupDir, "0000.bak");
        File.WriteAllBytes(backupPath, "OLD-PAYLOAD"u8.ToArray());

        var payload = new Dictionary<string, object?>
        {
            ["schemaVersion"] = ClientUpdateTransactionStore.JournalSchemaVersion,
            ["transactionId"] = txId,
            ["clientDir"] = dir,
            ["stagingRoot"] = jobRoot,
            ["backupDir"] = backupDir,
            ["versionBackupDir"] = versionBackupDir,
            ["previousVersion"] = "1.0.6",
            ["targetVersion"] = "1.0.8",
            ["manifestGenerationId"] = "gen-l1",
            ["state"] = ClientUpdateState.RestartPending.ToString(),
            ["files"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["relativePath"] = "Data/patch.bin",
                    ["stagedPath"] = Path.Combine(jobRoot, "files", "Data", "patch.bin"),
                    ["targetPath"] = targetFile,
                    ["expectedSha256"] = Convert.ToHexString(SHA256.HashData("NEW-PAYLOAD"u8.ToArray())).ToLowerInvariant(),
                    ["expectedSize"] = 11L,
                    ["backupPath"] = backupPath,
                    ["targetExistedBefore"] = true,
                    ["appliedToTarget"] = true,
                    ["rolledBack"] = false,
                },
            },
            ["versionBackups"] = Array.Empty<object>(),
            ["relaunchServerKey"] = "srv-1",
            ["relaunchSeason"] = "s6",
            ["runnerPid"] = runnerPid,
            ["lastError"] = null,
            ["updatedUtc"] = updatedUtc,
        };
        if (runnerProcessName is not null)
        {
            payload["runnerProcessName"] = runnerProcessName;
        }

        if (runnerStartTimeUtcTicks is not null)
        {
            payload["runnerStartTimeUtcTicks"] = runnerStartTimeUtcTicks;
        }

        File.WriteAllText(ClientUpdateTransactionStore.JournalPath(dir), JsonSerializer.Serialize(payload));
        return targetFile;
    }

    private static string FindClientLauncherProjectDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "server", "src", "ClientLauncher", "HNMO.ClientLauncher.csproj");
            if (File.Exists(candidate))
            {
                return Path.GetDirectoryName(candidate)!;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate server/src/ClientLauncher from test base directory.");
    }

    private static Process StartSleeperProcess()
    {
        var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 20\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start sleeper test process.");
    }

    private static void KillProcessSafely(Process? proc)
    {
        if (proc is null)
        {
            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
        }
        catch
        {
        }
        finally
        {
            proc.Dispose();
        }
    }

    private static ProtocolRegistrySnapshot CaptureProtocolRegistrySnapshot()
    {
        var basePath = $@"Software\Classes\{UriSchemeRegistrar.Scheme}";
        using var root = Registry.CurrentUser.OpenSubKey(basePath);
        if (root is null)
        {
            return new ProtocolRegistrySnapshot(Existed: false, null, null, null, null);
        }

        using var icon = root.OpenSubKey("DefaultIcon");
        using var cmd = root.OpenSubKey(@"shell\open\command");
        return new ProtocolRegistrySnapshot(
            Existed: true,
            root.GetValue(string.Empty) as string,
            root.GetValue("URL Protocol") as string,
            icon?.GetValue(string.Empty) as string,
            cmd?.GetValue(string.Empty) as string);
    }

    private static void RestoreProtocolRegistrySnapshot(ProtocolRegistrySnapshot snap)
    {
        var basePath = $@"Software\Classes\{UriSchemeRegistrar.Scheme}";
        try
        {
            if (!snap.Existed)
            {
                Registry.CurrentUser.DeleteSubKeyTree(basePath, throwOnMissingSubKey: false);
                return;
            }

            using var root = Registry.CurrentUser.CreateSubKey(basePath);
            if (root is null)
            {
                return;
            }

            SetOrDeleteValue(root, string.Empty, snap.RootDefault);
            SetOrDeleteValue(root, "URL Protocol", snap.UrlProtocol);
            using var icon = root.CreateSubKey("DefaultIcon");
            if (icon is not null)
            {
                SetOrDeleteValue(icon, string.Empty, snap.DefaultIcon);
            }

            using var cmd = root.CreateSubKey(@"shell\open\command");
            if (cmd is not null)
            {
                SetOrDeleteValue(cmd, string.Empty, snap.OpenCommand);
            }
        }
        catch
        {
        }
    }

    private static void SetOrDeleteValue(RegistryKey key, string name, string? value)
    {
        if (value is null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(name, value);
        }
    }

    private sealed record ProtocolRegistrySnapshot(
        bool Existed,
        string? RootDefault,
        string? UrlProtocol,
        string? DefaultIcon,
        string? OpenCommand);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class FailingAfterOffsetStream(byte[] source, int failAfterBytes) : Stream
    {
        private int _pos;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => source.Length;

        public override long Position
        {
            get => this._pos;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (this._pos >= failAfterBytes)
            {
                throw new IOException("Simulated network drop mid-transfer.");
            }

            var toCopy = Math.Min(count, failAfterBytes - this._pos);
            Buffer.BlockCopy(source, this._pos, buffer, offset, toCopy);
            this._pos += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
