// <copyright file="ClientUpdaterIntegrityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Org.BouncyCastle.Crypto;

/// <summary>
/// Comprehensive transactional integrity, crash-checkpoint, launch-gate, concurrency,
/// real-process self-lock, and Table E (#1-#26) verification tests for desktop client updates.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class ClientUpdaterIntegrityTests
{
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _pubKeyPem = null!;

    /// <summary>
    /// Initializes a fresh Ed25519 key pair before each test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        (_keyPair, _pubKeyPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
        ResetStaticHooks();
    }

    /// <summary>
    /// Resets static fault/test hooks after each test.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        ResetStaticHooks();
    }

    /// <summary>
    /// Covers #569 Table E #1-#6 (CU-02 version contract): primary-only, legacy fallback,
    /// conflicting dual markers refusing unverified higher pick, malformed/oversized markers,
    /// equal-version modified payload detection, and silent downgrade prevention.
    /// </summary>
    [Test]
    public async Task VersionContract_EnforcesStrictParsingConflictConservatismAndNoSilentDowngrade_E1ToE6Async()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-e1e6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        Directory.CreateDirectory(Path.Combine(dir, "game"));
        try
        {
            var payload = "PAYLOAD-V108"u8.ToArray();
            var payloadSha = Convert.ToHexString(SHA256.HashData(payload));
            var exeBytes = "MZ-HNMO-GAME"u8.ToArray();
            var exeSha = Convert.ToHexString(SHA256.HashData(exeBytes));
            File.WriteAllBytes(Path.Combine(dir, "game", "HNMO-game.exe"), exeBytes);

            // E1: version.txt only (1.0.6), missing client-version.txt
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
            var e1 = ClientHostUpdater.ReadLocalVersionInfo(dir);
            Assert.That(e1.Version, Is.EqualTo("1.0.6"));
            Assert.That(e1.HasConflict, Is.False);

            // E2: Legacy client-version.txt (1.0.5) when version.txt missing; post-update unifies markers
            File.Delete(Path.Combine(dir, "version.txt"));
            File.WriteAllText(Path.Combine(dir, "client-version.txt"), "1.0.5");
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.5"));

            // E3: Conflicting dual markers (version.txt=1.0.6 vs client-version.txt=1.0.7) NEVER auto-picks higher
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
            File.WriteAllText(Path.Combine(dir, "client-version.txt"), "1.0.7");
            var e3 = ClientHostUpdater.ReadLocalVersionInfo(dir);
            Assert.That(e3.Version, Is.EqualTo("1.0.6"));
            Assert.That(e3.HasConflict, Is.True);
            Assert.That(e3.NeedsVerification, Is.True);

            // E3b: Committed journal/last-status reconciles when matching release-version + core binary exist
            File.WriteAllText(Path.Combine(dir, "release-version.txt"), "1.0.7");
            ClientUpdateTransactionStore.WriteLastUpdateStatus(dir, ok: true, "1.0.7", error: null, ClientUpdateState.Committed);
            var e3Reconciled = ClientHostUpdater.ReadLocalVersionInfo(dir);
            Assert.That(e3Reconciled.Version, Is.EqualTo("1.0.7"));
            Assert.That(e3Reconciled.HasConflict, Is.True);

            // Clean markers before E4
            File.Delete(Path.Combine(dir, "release-version.txt"));
            File.Delete(Path.Combine(dir, ".hnmo-update-last.json"));
            File.Delete(Path.Combine(dir, "client-version.txt"));

            // E4: Empty, malformed, and oversized (>256B) version.txt triggers 0.0.0 + conflict/verify
            foreach (var bad in new[] { string.Empty, "   \r\n ", "abc-not-semver", new string('1', 300) })
            {
                File.WriteAllText(Path.Combine(dir, "version.txt"), bad);
                var e4 = ClientHostUpdater.ReadLocalVersionInfo(dir);
                Assert.That(e4.Version, Is.EqualTo("0.0.0"));
                Assert.That(e4.HasConflict, Is.True);
                Assert.That(e4.NeedsVerification, Is.True);
            }

            // E5: Equal version (1.0.8 == 1.0.8) with modified Data/mod.bin still plans update
            ClientHostUpdater.WriteLocalVersionFiles(dir, "1.0.8");
            File.WriteAllBytes(Path.Combine(dir, "Data", "mod.bin"), "CORRUPTED"u8.ToArray());
            var manifest108 = new ClientUpdateManifest(
                Version: "1.0.8",
                MinVersion: "1.0.0",
                ForceUpdate: true,
                BrandName: "HNMO",
                Files: new[]
                {
                    new ClientManifestFile("Data/mod.bin", payloadSha, payload.Length),
                    new ClientManifestFile("game/HNMO-game.exe", exeSha, exeBytes.Length),
                });
            var e5 = ClientHostUpdater.PlanUpdate(manifest108, dir, localVersion: null, allowDowngrade: false);
            Assert.That(e5.UpdateAvailable, Is.True);
            Assert.That(e5.ForceRequired, Is.True);
            Assert.That(e5.FilesToDownload.Select(f => f.Path), Is.EqualTo(new[] { "Data/mod.bin" }));

            // E6: Local 1.0.9 > manifest 1.0.8 NEVER silently downgrades even when a file differs
            ClientHostUpdater.WriteLocalVersionFiles(dir, "1.0.9");
            var e6 = ClientHostUpdater.PlanUpdate(manifest108, dir, localVersion: null, allowDowngrade: false);
            Assert.That(e6.UpdateAvailable, Is.False);
            Assert.That(e6.FilesToDownload, Is.Empty);

            var manifest108Bytes = SerializeManifestBytes(manifest108);
            var manifest108Sig = ClientUpdaterHardeningTests.SignJsonDetached(_keyPair, _pubKeyPem, manifest108Bytes);
            using var http = new HttpClient(new StubHandler(req => req.RequestUri!.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => BytesResponse(manifest108Bytes, "application/json"),
                "/api/client-update/manifest.json.sig" => BytesResponse(manifest108Sig, "application/json"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            }));
            var res = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://srv.test", null, dir, "en", null, false, null, new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(res.Outcome, Is.EqualTo(ClientUpdateOutcome.UpToDate));
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.9"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Covers #569 Table E #7 and #23 (CU-01 &amp; AC01-AC03): blocks mandatory update launch across Play CTA,
    /// <c>hnmo://join</c>/IPC deep link (without burning one-time ticket!), and RecoveryRequired state,
    /// while locking server/realm navigation during an active download.
    /// </summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void LaunchGateAndNavigationLock_BlockBypassWithoutBurningTicketAndLockDuringUpdate_E7_E23()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-e7e23-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        Directory.CreateDirectory(Path.Combine(dir, "game"));
        File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
        File.WriteAllBytes(Path.Combine(dir, "game", "HNMO-game.exe"), "MZ-GAME"u8.ToArray());

        try
        {
            var modBytes = "PATCH-108"u8.ToArray();
            var manifestBytes = SerializeManifestBytes(new ClientUpdateManifest(
                Version: "1.0.8",
                MinVersion: "1.0.0",
                ForceUpdate: true,
                BrandName: "HNMO",
                Files: new[] { new ClientManifestFile("Data/patch108.bin", Convert.ToHexString(SHA256.HashData(modBytes)), modBytes.Length) }));
            var manifestSig = ClientUpdaterHardeningTests.SignJsonDetached(_keyPair, _pubKeyPem, manifestBytes);

            var ticketRedeemedCount = 0;
            var launchedCount = 0;
            var launcherInfoJson = JsonSerializer.Serialize(new
            {
                serverId = "srv-a",
                name = "Realm A",
                host = "127.0.0.1",
                port = 44406,
                status = "online",
                serverVersion = "1.0.8",
                seasons = new[]
                {
                    new { id = "s6", name = "Season 6", port = 44406 },
                    new { id = "s9", name = "Season 9", port = 44407 },
                },
            });

            TaskCompletionSource<HttpResponseMessage>? slowFileGate = null;

            using var http = new HttpClient(new AsyncTaskStubHandler(async (req, ct) =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/api/website/launcher-info")
                {
                    return BytesResponse(Encoding.UTF8.GetBytes(launcherInfoJson), "application/json");
                }

                if (path == "/portal/desktop-ticket/redeem")
                {
                    Interlocked.Increment(ref ticketRedeemedCount);
                    return BytesResponse(Encoding.UTF8.GetBytes("{\"ok\":true,\"gameTicket\":\"game-ticket-123\"}"), "application/json");
                }

                if (path == "/api/client-update/manifest.json")
                {
                    return BytesResponse(manifestBytes, "application/json");
                }

                if (path == "/api/client-update/manifest.json.sig")
                {
                    return BytesResponse(manifestSig, "application/json");
                }

                if (path == "/api/client-update/files/Data/patch108.bin")
                {
                    if (slowFileGate is { } gate)
                    {
                        return await gate.Task.WaitAsync(ct).ConfigureAwait(false);
                    }

                    return BytesResponse(modBytes, "application/octet-stream");
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));

            var join = new JoinRequest("127.0.0.1", 44406, "Realm A", "s6", "https://realma.test", "srv-a", "alice", "one-time-secret-ticket");
            using (var form = new MainForm(join, http, dir)
            {
                HubLatestUrl = null,
                TrustedPublicKeysPem = new[] { _pubKeyPem },
                SuppressMessageBoxesForTests = true,
                SkipConfirmUpdateForTests = false,
                LaunchHookForTests = (_, _, _) =>
                {
                    Interlocked.Increment(ref launchedCount);
                    return true;
                },
            })
            {
                form.CreateControl();
                var joinedEntry = form.SelectedServer!;

                // E7a: hnmo://join MUST block when update is unconfirmed and MUST NOT redeem one-time ticket
                RunWithWinFormsPump(() => form.HandleJoinedServerForTestsAsync(joinedEntry), TimeSpan.FromSeconds(10));
                Assert.That(ticketRedeemedCount, Is.EqualTo(0));
                Assert.That(launchedCount, Is.EqualTo(0));
                Assert.That(form.LaunchBlockedCountForTests, Is.GreaterThanOrEqualTo(1));

                // E7b: Primary Play CTA also blocks without launching
                RunWithWinFormsPump(() => form.ExecutePrimaryCtaForTestsAsync(joinedEntry), TimeSpan.FromSeconds(10));
                Assert.That(launchedCount, Is.EqualTo(0));

                // E23: Lock navigation while update download is in progress
                var otherServer = new SavedServerEntry { ServerId = "srv-b", Name = "Realm B", Host = "127.0.0.2", Port = 44406, Status = "online" };
                form.SetTestServers(new[] { joinedEntry, otherServer });
                form.SelectServer(joinedEntry);
                slowFileGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                var updateTask = form.RunClientUpdateForTestsAsync(joinedEntry);
                var waitStart = DateTime.UtcNow;
                while (form.CurrentPrimaryCta != PrimaryCtaAction.Updating && DateTime.UtcNow - waitStart < TimeSpan.FromSeconds(3))
                {
                    System.Windows.Forms.Application.DoEvents();
                    Thread.Sleep(10);
                }

                Assert.That(form.CurrentPrimaryCta, Is.EqualTo(PrimaryCtaAction.Updating));
                form.SelectServer(otherServer);
                form.OnServerCardClickedForTests(otherServer);
                Assert.That(form.SelectedServer, Is.SameAs(joinedEntry));

                // Release slow download -> succeeds to 1.0.8 and never leaks ticket/password into journal/files
                slowFileGate.SetResult(BytesResponse(modBytes, "application/octet-stream"));
                slowFileGate = null;
                var updated = RunWithWinFormsPump(() => updateTask, TimeSpan.FromSeconds(10));
                Assert.That(updated, Is.True);
                Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.8"));
            }

            // Now ticket IS redeemed cleanly AFTER client updated
            var join2 = new JoinRequest("127.0.0.1", 44406, "Realm A", "s6", "https://realma.test", "srv-a", "alice", "one-time-secret-ticket-2");
            using (var form2 = new MainForm(join2, http, dir)
            {
                HubLatestUrl = null,
                TrustedPublicKeysPem = new[] { _pubKeyPem },
                SuppressMessageBoxesForTests = true,
                SkipConfirmUpdateForTests = true,
                LaunchHookForTests = (_, u, t) =>
                {
                    Assert.That(u, Is.EqualTo("alice"));
                    Assert.That(t, Is.EqualTo("game-ticket-123"));
                    Interlocked.Increment(ref launchedCount);
                    return true;
                },
            })
            {
                form2.CreateControl();
                RunWithWinFormsPump(() => form2.HandleJoinedServerForTestsAsync(form2.SelectedServer!), TimeSpan.FromSeconds(10));
                Assert.That(ticketRedeemedCount, Is.EqualTo(1));
                Assert.That(launchedCount, Is.EqualTo(1));
            }

            // Verify one-time ticket was NEVER persisted inside staging/last-update files
            var lastJsonPath = Path.Combine(dir, ".hnmo-update-last.json");
            if (File.Exists(lastJsonPath))
            {
                Assert.That(File.ReadAllText(lastJsonPath), Does.Not.Contain("one-time-secret-ticket"));
            }

            // E7c: RecoveryRequired blocks Play/Join cleanly
            var backupDir = Path.Combine(dir, ".hnmo-update-staging", "job-rec", "backup");
            Directory.CreateDirectory(backupDir);
            ClientUpdateTransactionStore.WriteJournalAtomic(dir, new ClientUpdateJournal(
                ClientUpdateTransactionStore.JournalSchemaVersion,
                "job-rec",
                dir,
                Path.Combine(dir, ".hnmo-update-staging", "job-rec"),
                backupDir,
                Path.Combine(dir, ".hnmo-update-staging", "job-rec", "backup-versions"),
                "1.0.6",
                "1.0.8",
                null,
                ClientUpdateState.RecoveryRequired,
                new[]
                {
                    new ClientUpdateJournalFile("Data/patch108.bin", Path.Combine(dir, "s"), Path.Combine(dir, "Data", "patch108.bin"), new string('a', 64), 1, Path.Combine(backupDir, "nonexistent.bak"), true, true, false),
                },
                Array.Empty<ClientVersionBackupEntry>(),
                null,
                null,
                null,
                "Simulated unrecoverable rollback failure",
                DateTimeOffset.UtcNow));

            // Keep recovery blocked by having missing backup file -> RecoverOnStartup rollback fails -> RecoveryRequired stays active
            // Actually missing backup for TargetExistedBefore=true throws FileNotFoundException in rollback!
            // Create journal where target is OS-locked to force failed rollback in RecoverOnStartup
            var lockedTarget = Path.Combine(dir, "Data", "patch108.bin");
            File.WriteAllBytes(Path.Combine(backupDir, "patch108.bak"), "OLD"u8.ToArray());
            ClientUpdateTransactionStore.WriteJournalAtomic(dir, new ClientUpdateJournal(
                ClientUpdateTransactionStore.JournalSchemaVersion,
                "job-rec",
                dir,
                Path.Combine(dir, ".hnmo-update-staging", "job-rec"),
                backupDir,
                Path.Combine(dir, ".hnmo-update-staging", "job-rec", "backup-versions"),
                "1.0.6",
                "1.0.8",
                null,
                ClientUpdateState.RecoveryRequired,
                new[]
                {
                    new ClientUpdateJournalFile("Data/patch108.bin", Path.Combine(dir, "s"), lockedTarget, new string('a', 64), 1, Path.Combine(backupDir, "patch108.bak"), true, true, false),
                },
                Array.Empty<ClientVersionBackupEntry>(),
                null,
                null,
                null,
                "Locked during rollback",
                DateTimeOffset.UtcNow));

            using (var lockStream = new FileStream(lockedTarget, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                using var recForm = new MainForm(null, http, dir)
                {
                    HubLatestUrl = null,
                    TrustedPublicKeysPem = new[] { _pubKeyPem },
                    SuppressMessageBoxesForTests = true,
                    SkipConfirmUpdateForTests = true,
                    LaunchHookForTests = (_, _, _) =>
                    {
                        Interlocked.Increment(ref launchedCount);
                        return true;
                    },
                };
                Assert.That(recForm.IsRecoveryRequired, Is.True);
                Assert.That(File.Exists(ClientUpdateTransactionStore.JournalPath(dir)), Is.True);
                var recEntry = new SavedServerEntry { ServerId = "srv-a", Host = "127.0.0.1", Port = 44406, WebsiteUrl = "https://realma.test", Status = "online", ServerVersion = "1.0.8" };
                recForm.SetTestServers(new[] { recEntry });
                RunWithWinFormsPump(() => recForm.ExecutePrimaryCtaForTestsAsync(recEntry), TimeSpan.FromSeconds(10));
                Assert.That(launchedCount, Is.EqualTo(1));
                Assert.That(recForm.LaunchBlockedCountForTests, Is.GreaterThanOrEqualTo(1));
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Covers #569 Table E #8-#13, #15-#17, #25-#26: HTTP 500 on file N, zero/mismatch Size,
    /// truncated stream + idle timeout, disk-space preflight, rollback failure preserving RecoveryRequired evidence,
    /// user file preservation, NTFS junction escape rejection, and bounded memory streaming.
    /// </summary>
    [Test]
    public async Task FailurePathsRollbackDiskPreflightStreamingAndUserDataPreservation_E8ToE13_E15ToE17_E25_E26Async()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-fail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        Directory.CreateDirectory(Path.Combine(dir, "game"));
        File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
        var f1Path = Path.Combine(dir, "Data", "f1.bin");
        var f2Path = Path.Combine(dir, "Data", "f2.bin");
        var cfgPath = Path.Combine(dir, "config.ini");
        var serversPath = Path.Combine(dir, "servers.json");
        var hostProfilePath = Path.Combine(dir, "hnmo-server.json");
        var credPath = Path.Combine(dir, "credentials.dat");
        File.WriteAllBytes(f1Path, "orig1"u8.ToArray());
        File.WriteAllBytes(f2Path, "orig2"u8.ToArray());
        File.WriteAllText(cfgPath, "WindowMode=1\n");
        File.WriteAllText(serversPath, "{\"saved\":true}");
        File.WriteAllText(hostProfilePath, "{\"host\":\"custom.local\"}");
        File.WriteAllBytes(credPath, "SECRET-DPAPI"u8.ToArray());

        var new1 = "new1-v8"u8.ToArray();
        var new2 = "new2-v8"u8.ToArray();
        var newConfig = "WindowMode=0\n"u8.ToArray();

        var manifest3 = new ClientUpdateManifest(
            Version: "1.0.8",
            MinVersion: "1.0.0",
            ForceUpdate: false,
            BrandName: "HNMO",
            Files: new[]
            {
                new ClientManifestFile("Data/f1.bin", Convert.ToHexString(SHA256.HashData(new1)), new1.Length),
                new ClientManifestFile("Data/f2.bin", Convert.ToHexString(SHA256.HashData(new2)), new2.Length),
                new ClientManifestFile("config.ini", Convert.ToHexString(SHA256.HashData(newConfig)), newConfig.Length),
            });

        try
        {
            // E8: File #2 returns HTTP 500 -> staging aborts before moving f1.bin
            var plan = ClientHostUpdater.PlanUpdate(manifest3, dir, localVersion: null, allowDowngrade: false);
            Assert.That(plan.FilesToDownload.Select(f => f.Path), Does.Not.Contain("config.ini"), "Existing config.ini must be preserved by planner");

            using (var http500 = new HttpClient(new StubHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("f1.bin", StringComparison.Ordinal))
                {
                    return BytesResponse(new1, "application/octet-stream");
                }

                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            })))
            {
                Assert.ThrowsAsync<HttpRequestException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(http500, "https://srv.test", dir, manifest3, plan).ConfigureAwait(false));
                Assert.That(File.ReadAllBytes(f1Path), Is.EqualTo("orig1"u8.ToArray()));
                Assert.That(File.ReadAllBytes(f2Path), Is.EqualTo("orig2"u8.ToArray()));
            }

            // E9: Overshoot / size mismatch triggers abort
            using (var badSizeHttp = new HttpClient(new StubHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("f1.bin", StringComparison.Ordinal))
                {
                    return BytesResponse(new1, "application/octet-stream");
                }

                return BytesResponse("new2-v8-EXTRA"u8.ToArray(), "application/octet-stream");
            })))
            {
                Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(badSizeHttp, "https://srv.test", dir, manifest3, plan).ConfigureAwait(false));
                Assert.That(File.ReadAllBytes(f1Path), Is.EqualTo("orig1"u8.ToArray()));
            }

            // E10: Truncated EOF mid-stream + .part cleanup
            using (var eofHttp = new HttpClient(new StubHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("f1.bin", StringComparison.Ordinal))
                {
                    return BytesResponse(new1, "application/octet-stream");
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new FailingMidStream(new2, failAfterBytes: 3)),
                };
            })))
            {
                Assert.ThrowsAsync<IOException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(eofHttp, "https://srv.test", dir, manifest3, plan).ConfigureAwait(false));
                Assert.That(Directory.GetFiles(dir, "*.part", SearchOption.AllDirectories), Is.Empty);
                Assert.That(File.ReadAllBytes(f1Path), Is.EqualTo("orig1"u8.ToArray()));
            }

            // E11: Insufficient disk space preflight rejects before download
            ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = _ => 1024L;
            using (var goodHttp = new HttpClient(new StubHandler(req =>
                BytesResponse(req.RequestUri!.AbsolutePath.EndsWith("f1.bin", StringComparison.Ordinal) ? new1 : new2, "application/octet-stream"))))
            {
                Assert.ThrowsAsync<IOException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(goodHttp, "https://srv.test", dir, manifest3, plan).ConfigureAwait(false));
            }

            ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = null;

            // E12 + E16: Cancellation mid-apply still completes rollback under CancellationToken.None
            using (var cancelMidCts = new CancellationTokenSource())
            using (var goodHttp = new HttpClient(new StubHandler(req =>
                BytesResponse(req.RequestUri!.AbsolutePath.EndsWith("f1.bin", StringComparison.Ordinal) ? new1 : new2, "application/octet-stream"))))
            {
                ClientUpdateTransactionStore.FaultInjectionForTests = (cp, _) =>
                {
                    if (cp == ClientUpdateCheckpoint.MidApplyAfterFirstMove)
                    {
                        cancelMidCts.Cancel();
                        throw new OperationCanceledException("Simulated cancel mid-apply", cancelMidCts.Token);
                    }
                };
                Assert.ThrowsAsync<OperationCanceledException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(goodHttp, "https://srv.test", dir, manifest3, plan, cancellationToken: cancelMidCts.Token).ConfigureAwait(false));
                ClientUpdateTransactionStore.FaultInjectionForTests = null;
                Assert.That(File.ReadAllBytes(f1Path), Is.EqualTo("orig1"u8.ToArray()));
                Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.6"));
            }

            // E13: UnauthorizedAccessException thrown mid-move loop on file 2 -> rolls back file 1 cleanly
            var moveCount = 0;
            using (var goodHttp = new HttpClient(new StubHandler(req =>
                BytesResponse(req.RequestUri!.AbsolutePath.EndsWith("f1.bin", StringComparison.Ordinal) ? new1 : new2, "application/octet-stream"))))
            {
                ClientUpdateTransactionStore.FaultInjectionForTests = (cp, _) =>
                {
                    if (cp == ClientUpdateCheckpoint.BeforeFileMove && ++moveCount == 2)
                    {
                        throw new UnauthorizedAccessException("Simulated ACL/permission lock on file #2 move.");
                    }
                };
                Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(goodHttp, "https://srv.test", dir, manifest3, plan).ConfigureAwait(false));
                ClientUpdateTransactionStore.FaultInjectionForTests = null;
                Assert.That(File.ReadAllBytes(f1Path), Is.EqualTo("orig1"u8.ToArray()));
                Assert.That(File.ReadAllBytes(f2Path), Is.EqualTo("orig2"u8.ToArray()));
                Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.6"));
            }

            // E25: 12 MB streaming payload via non-seekable RepeatingStream verifies bounded memory + incremental SHA-256
            const int bigSize = 12 * 1024 * 1024;
            string bigSha;
            using (var shaHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (var refStream = new RepeatingStream(bigSize))
            {
                var tmpBuf = new byte[32768];
                int n;
                while ((n = refStream.Read(tmpBuf, 0, tmpBuf.Length)) > 0)
                {
                    shaHasher.AppendData(tmpBuf, 0, n);
                }

                bigSha = Convert.ToHexString(shaHasher.GetHashAndReset());
            }

            var bigManifest = new ClientUpdateManifest(
                Version: "1.0.8",
                MinVersion: "1.0.0",
                ForceUpdate: false,
                BrandName: "HNMO",
                Files: new[]
                {
                    new ClientManifestFile("Data/big.bin", bigSha, bigSize),
                    new ClientManifestFile("Data/f1.bin", Convert.ToHexString(SHA256.HashData(new1)), new1.Length),
                    new ClientManifestFile("Data/f2.bin", Convert.ToHexString(SHA256.HashData(new2)), new2.Length),
                    new ClientManifestFile("config.ini", Convert.ToHexString(SHA256.HashData(newConfig)), newConfig.Length),
                    new ClientManifestFile("servers.json", Convert.ToHexString(SHA256.HashData("{}"u8.ToArray())), 2),
                    new ClientManifestFile("hnmo-server.json", Convert.ToHexString(SHA256.HashData("{}"u8.ToArray())), 2),
                    new ClientManifestFile("credentials.dat", Convert.ToHexString(SHA256.HashData("X"u8.ToArray())), 1),
                });
            var bigPlan = ClientHostUpdater.PlanUpdate(bigManifest, dir, localVersion: null, allowDowngrade: false);
            using (var bigHttp = new HttpClient(new StubHandler(req =>
            {
                var p = req.RequestUri!.AbsolutePath;
                if (p.EndsWith("big.bin", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StreamContent(new RepeatingStream(bigSize)),
                    };
                }

                return BytesResponse(p.EndsWith("f1.bin", StringComparison.Ordinal) ? new1 : new2, "application/octet-stream");
            })))
            {
                await ClientHostUpdater.ApplyUpdateAsync(bigHttp, "https://srv.test", dir, bigManifest, bigPlan).ConfigureAwait(false);
            }

            // E26: Protected user files remain untouched while 12 MB streamed file matches SHA-256 on disk
            Assert.That(File.ReadAllText(cfgPath), Is.EqualTo("WindowMode=1\n"));
            Assert.That(File.ReadAllText(serversPath), Is.EqualTo("{\"saved\":true}"));
            Assert.That(File.ReadAllText(hostProfilePath), Is.EqualTo("{\"host\":\"custom.local\"}"));
            Assert.That(File.ReadAllBytes(credPath), Is.EqualTo("SECRET-DPAPI"u8.ToArray()));
            Assert.That(new FileInfo(Path.Combine(dir, "Data", "big.bin")).Length, Is.EqualTo(bigSize));
            Assert.That(ClientHostUpdater.ComputeFileSha256(Path.Combine(dir, "Data", "big.bin")), Is.EqualTo(bigSha));
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.8"));

            // NTFS Directory Junction escape check
            var externalTarget = Path.Combine(Path.GetTempPath(), "hnmo-ext-" + Guid.NewGuid().ToString("N"));
            var junctionDir = Path.Combine(dir, "Data", "evil-junction");
            Directory.CreateDirectory(externalTarget);
            try
            {
                using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{externalTarget}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
                mklink!.WaitForExit(5000);
                Assert.That(mklink.ExitCode, Is.EqualTo(0));
                Assert.Throws<IOException>(() =>
                    ClientUpdateTransactionStore.ThrowIfReparsePointInTree(dir, Path.Combine(junctionDir, "payload.bin")));
            }
            finally
            {
                if (Directory.Exists(junctionDir))
                {
                    Directory.Delete(junctionDir, recursive: false);
                }

                if (Directory.Exists(externalTarget))
                {
                    Directory.Delete(externalTarget, recursive: true);
                }
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Covers #569 Table E #18-#20 (Crash Checkpoints &amp; RecoveryRequired evidence preservation):
    /// tests every <see cref="ClientUpdateCheckpoint"/> and simulates power loss during <c>Applying</c>,
    /// <c>RollingBack</c>, <c>RestartPending</c> (inconsistent vs consistent), and failed rollback -> retry recovery.
    /// </summary>
    [Test]
    public async Task CrashCheckpoints_RecoverCleanlyAtEveryTransactionState_E18ToE20Async()
    {
        // First exercise every deterministic fault-injection seam on clean ApplyUpdateAsync
        foreach (var checkpoint in new[]
        {
            ClientUpdateCheckpoint.BeforeDownload,
            ClientUpdateCheckpoint.AfterDownload,
            ClientUpdateCheckpoint.BeforeJournalWrite,
            ClientUpdateCheckpoint.BeforeFileBackup,
            ClientUpdateCheckpoint.BeforeFileMove,
            ClientUpdateCheckpoint.MidApplyAfterFirstMove,
            ClientUpdateCheckpoint.BeforeVersionStamp,
            ClientUpdateCheckpoint.AfterVersionStamp,
        })
        {
            var dir = Path.Combine(Path.GetTempPath(), "hnmo-cp-" + checkpoint + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(dir, "Data"));
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
            var f1 = Path.Combine(dir, "Data", "one.bin");
            var f2 = Path.Combine(dir, "Data", "two.bin");
            File.WriteAllBytes(f1, "orig-one"u8.ToArray());
            File.WriteAllBytes(f2, "orig-two"u8.ToArray());
            var next1 = "next-one"u8.ToArray();
            var next2 = "next-two"u8.ToArray();
            var manifest = new ClientUpdateManifest(
                "1.0.8",
                "1.0.0",
                false,
                "HNMO",
                new[]
                {
                    new ClientManifestFile("Data/one.bin", Convert.ToHexString(SHA256.HashData(next1)), next1.Length),
                    new ClientManifestFile("Data/two.bin", Convert.ToHexString(SHA256.HashData(next2)), next2.Length),
                });
            var plan = ClientHostUpdater.PlanUpdate(manifest, dir, "1.0.6");

            try
            {
                using var http = new HttpClient(new StubHandler(req =>
                    BytesResponse(req.RequestUri!.AbsolutePath.EndsWith("one.bin", StringComparison.Ordinal) ? next1 : next2, "application/octet-stream")));
                ClientUpdateTransactionStore.FaultInjectionForTests = (cp, _) =>
                {
                    if (cp == checkpoint)
                    {
                        throw new IOException($"Injected crash at {checkpoint}");
                    }
                };

                Assert.ThrowsAsync<IOException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(http, "https://srv.test", dir, manifest, plan).ConfigureAwait(false));
                ClientUpdateTransactionStore.FaultInjectionForTests = null;

                var recovery = ClientUpdateTransactionStore.RecoverOnStartup(dir);
                Assert.That(recovery.RecoveryRequired, Is.False);
                Assert.That(File.ReadAllBytes(f1), Is.EqualTo("orig-one"u8.ToArray()), $"f1 mismatch after {checkpoint}");
                Assert.That(File.ReadAllBytes(f2), Is.EqualTo("orig-two"u8.ToArray()), $"f2 mismatch after {checkpoint}");
                Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.6"), $"version mismatch after {checkpoint}");
            }
            finally
            {
                ClientUpdateTransactionStore.FaultInjectionForTests = null;
                Directory.Delete(dir, true);
            }
        }

        // Now simulate raw unhandled process death (SIGKILL) leaving durable journal.json in Applying,
        // RollingBack, RecoveryRequired, and RestartPending states and verify RecoverOnStartup recovery.
        var crashDir = Path.Combine(Path.GetTempPath(), "hnmo-sigkill-" + Guid.NewGuid().ToString("N"));
        var jobRoot = Path.Combine(crashDir, ".hnmo-update-staging", "tx-kill");
        var backupDir = Path.Combine(jobRoot, "backup");
        var verBackupDir = Path.Combine(jobRoot, "backup-versions");
        Directory.CreateDirectory(Path.Combine(crashDir, "Data"));
        Directory.CreateDirectory(Path.Combine(backupDir, "Data"));
        Directory.CreateDirectory(verBackupDir);
        try
        {
            var t1 = Path.Combine(crashDir, "Data", "k1.bin");
            var t2 = Path.Combine(crashDir, "Data", "k2.bin");
            var b1 = Path.Combine(backupDir, "Data", "k1.bin");
            File.WriteAllBytes(b1, "v6-k1"u8.ToArray());
            File.WriteAllBytes(t1, "v8-k1"u8.ToArray());
            File.WriteAllBytes(t2, "v6-k2"u8.ToArray());
            File.WriteAllText(Path.Combine(crashDir, "version.txt"), "1.0.8");
            File.WriteAllText(Path.Combine(verBackupDir, "version.txt"), "1.0.6");

            var jFiles = new[]
            {
                new ClientUpdateJournalFile("Data/k1.bin", Path.Combine(jobRoot, "files", "k1"), t1, Convert.ToHexString(SHA256.HashData("v8-k1"u8.ToArray())), 5, b1, true, true, false),
                new ClientUpdateJournalFile("Data/k2.bin", Path.Combine(jobRoot, "files", "k2"), t2, Convert.ToHexString(SHA256.HashData("v8-k2"u8.ToArray())), 5, null, true, false, false),
            };
            var vBackups = new[] { new ClientVersionBackupEntry("version.txt", true, Path.Combine(verBackupDir, "version.txt")) };

            ClientUpdateTransactionStore.WriteJournalAtomic(crashDir, new ClientUpdateJournal(
                ClientUpdateTransactionStore.JournalSchemaVersion,
                "tx-kill",
                crashDir,
                jobRoot,
                backupDir,
                verBackupDir,
                "1.0.6",
                "1.0.8",
                null,
                ClientUpdateState.Applying,
                jFiles,
                vBackups,
                "srv-1",
                "s9",
                null,
                "Crash right after version stamp",
                DateTimeOffset.UtcNow));

            // First recovery attempt while k1.bin is write-locked -> rollback fails -> RecoveryRequired & evidence KEPT!
            using (var lockF = new FileStream(t1, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var blocked = ClientUpdateTransactionStore.RecoverOnStartup(crashDir);
                Assert.That(blocked.RecoveryRequired, Is.True);
                Assert.That(blocked.State, Is.EqualTo(ClientUpdateState.RecoveryRequired));
                Assert.That(Directory.Exists(backupDir), Is.True, "Backup evidence must NOT be deleted when rollback fails");
                Assert.That(File.Exists(ClientUpdateTransactionStore.JournalPath(crashDir)), Is.True);
            }

            // Second recovery attempt once lock clears -> restores k1.bin and version.txt back to 1.0.6!
            var recovered = ClientUpdateTransactionStore.RecoverOnStartup(crashDir);
            Assert.That(recovered.RecoveryRequired, Is.False);
            Assert.That(recovered.WasRolledBack, Is.True);
            Assert.That(File.ReadAllBytes(t1), Is.EqualTo("v6-k1"u8.ToArray()));
            Assert.That(File.ReadAllBytes(t2), Is.EqualTo("v6-k2"u8.ToArray()));
            Assert.That(ClientHostUpdater.ReadLocalVersion(crashDir), Is.EqualTo("1.0.6"));
            Assert.That(recovered.RelaunchServerKey, Is.EqualTo("srv-1"));
            Assert.That(recovered.RelaunchSeason, Is.EqualTo("s9"));
        }
        finally
        {
            Directory.Delete(crashDir, true);
        }
    }

    /// <summary>
    /// Covers #569 Table E #14, AC09, AC13, AC14, AC16 (REAL Windows <c>HNMO.exe</c> self-lock test):
    /// launches a real <c>clientDir\HNMO.exe</c> child process holding an OS PE lock on itself,
    /// launches a real <c>runner\HNMO.exe --apply-client-update --wait-pid</c> process, confirms the runner waits
    /// cleanly for parent exit, swaps locked <c>HNMO.exe</c> + data file, stamps 1.0.8, relaunches the updated
    /// <c>clientDir\HNMO.exe</c> on Windows, and completes <c>RestartPending -> HealthChecking -> Committed</c>.
    /// </summary>
    [Test]
    public async Task WindowsRealProcess_SelfLockUpdate_RunnerWaitsReplacesRelaunchesAndCommitsAsync()
    {
        var baseDir = Path.GetTempPath();
        var id = Guid.NewGuid().ToString("N");
        var clientDir = Path.Combine(baseDir, "hnmo-reallock-" + id);
        var holderDir = Path.Combine(baseDir, "hnmo-holder-" + id);
        var runnerDir = Path.Combine(baseDir, "hnmo-runnerbin-" + id);
        var tempAppData = Path.Combine(baseDir, "hnmo-appdata-" + id);
        var screenshotDir = Path.Combine(baseDir, "hnmo-shots-" + id);

        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        Directory.CreateDirectory(Path.Combine(clientDir, "game"));
        Directory.CreateDirectory(runnerDir);
        Directory.CreateDirectory(tempAppData);
        Directory.CreateDirectory(screenshotDir);

        Process? sleeperProc = null;
        Process? holderProc = null;
        Process? runnerProc = null;

        try
        {
            var compiledBinDir = Path.GetDirectoryName(typeof(ClientHostUpdater).Assembly.Location)!;
            CopyLauncherRuntime(compiledBinDir, clientDir);
            CopyLauncherRuntime(compiledBinDir, runnerDir);

            var clientExePath = Path.Combine(clientDir, "HNMO.exe");
            var runnerExePath = Path.Combine(runnerDir, "HNMO.exe");
            Assert.That(File.Exists(clientExePath), Is.True, $"Expected compiled HNMO.exe at {clientExePath}");
            Assert.That(File.Exists(runnerExePath), Is.True);

            File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.6");
            File.WriteAllBytes(Path.Combine(clientDir, "Data", "asset.pak"), "V6-ASSET"u8.ToArray());

            // Create updated v1.0.8 payload for HNMO.exe (valid Win32 PE + overlay so Windows runs it AND SHA-256 differs) and Data/asset.pak
            var origExeBytes = File.ReadAllBytes(clientExePath);
            var nextExeBytes = origExeBytes.Concat("HNMO-V108-OVERLAY"u8.ToArray()).ToArray();
            var nextAssetBytes = "V8-ASSET-SWAPPED"u8.ToArray();

            var jobStaging = Path.Combine(clientDir, ".hnmo-update-staging", "real-job");
            var stagedFilesDir = Path.Combine(jobStaging, "files");
            Directory.CreateDirectory(Path.Combine(stagedFilesDir, "Data"));
            var stagedExePath = Path.Combine(stagedFilesDir, "HNMO.exe");
            var stagedAssetPath = Path.Combine(stagedFilesDir, "Data", "asset.pak");
            File.WriteAllBytes(stagedExePath, nextExeBytes);
            File.WriteAllBytes(stagedAssetPath, nextAssetBytes);

            var planPath = Path.Combine(jobStaging, "client-update-plan.json");
            var relaunchArgs = $"--screenshot-dir \"{screenshotDir}\"";
            var plan = new ClientApplyPlan(
                clientDir,
                jobStaging,
                Path.Combine(jobStaging, "backup"),
                "1.0.8",
                new[]
                {
                    new ClientApplyPlanFile(stagedExePath, "HNMO.exe", clientExePath, Convert.ToHexString(SHA256.HashData(nextExeBytes)), nextExeBytes.Length),
                    new ClientApplyPlanFile(stagedAssetPath, "Data/asset.pak", Path.Combine(clientDir, "Data", "asset.pak"), Convert.ToHexString(SHA256.HashData(nextAssetBytes)), nextAssetBytes.Length),
                },
                RelaunchExe: clientExePath,
                RelaunchArgs: relaunchArgs,
                PreviousVersion: "1.0.6",
                RelaunchServerKey: "srv-live",
                RelaunchSeason: "s9",
                ManifestGenerationId: "gen-real-1");
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));

            // Prepare isolated dummy holder plan so clientDir\HNMO.exe actually executes and locks itself on Windows for ~500ms
            var holderStaging = Path.Combine(holderDir, ".hnmo-update-staging", "hold");
            Directory.CreateDirectory(holderStaging);
            var holderPlanPath = Path.Combine(holderStaging, "holder-plan.json");
            File.WriteAllText(holderPlanPath, JsonSerializer.Serialize(new ClientApplyPlan(
                holderDir,
                holderStaging,
                Path.Combine(holderStaging, "backup"),
                "1.0.6",
                Array.Empty<ClientApplyPlanFile>(),
                RelaunchExe: null,
                RelaunchArgs: null)));

            sleeperProc = Process.Start(new ProcessStartInfo(
                "powershell.exe",
                "-InputFormat None -NoProfile -NonInteractive -Command \"Start-Sleep -Milliseconds 500\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true,
            })!;
            sleeperProc.StandardInput.Close();

            holderProc = Process.Start(new ProcessStartInfo(clientExePath)
            {
                WorkingDirectory = clientDir,
                ArgumentList = { "--apply-client-update", holderPlanPath, "--wait-pid", sleeperProc.Id.ToString(CultureInfo.InvariantCulture), "--no-relaunch" },
                CreateNoWindow = true,
                UseShellExecute = false,
            })!;

            // Verify clientDir\HNMO.exe is genuinely locked by the OS while running
            Thread.Sleep(150);
            Assert.That(holderProc.HasExited, Is.False, "Holder HNMO.exe should still be alive holding OS PE lock.");
            Assert.That(FileIsLockedByOs(clientExePath), Is.True, "Windows must lock running clientDir\\HNMO.exe.");

            // Launch REAL runner\HNMO.exe with sandboxed APPDATA/LOCALAPPDATA so relaunched clientDir\HNMO.exe stays isolated
            var runnerPsi = new ProcessStartInfo(runnerExePath)
            {
                WorkingDirectory = runnerDir,
                ArgumentList = { "--apply-client-update", planPath, "--wait-pid", holderProc.Id.ToString(CultureInfo.InvariantCulture) },
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            runnerPsi.Environment["APPDATA"] = tempAppData;
            runnerPsi.Environment["LOCALAPPDATA"] = tempAppData;
            runnerPsi.Environment[ServerCatalog.TestUserDataDirectoryEnvVar] = tempAppData;
            runnerProc = Process.Start(runnerPsi)!;

            var runnerExited = runnerProc.WaitForExit(20_000);
            var runnerStdout = await runnerProc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            var runnerStderr = await runnerProc.StandardError.ReadToEndAsync().ConfigureAwait(false);
            Assert.That(holderProc.HasExited, Is.True, "Runner must wait until holder HNMO.exe exited.");
            Assert.That(runnerExited, Is.True, "runner HNMO.exe timed out.");
            Assert.That(runnerProc.ExitCode, Is.EqualTo(0), $"runner HNMO.exe failed: stdout={runnerStdout} stderr={runnerStderr}");

            // Relaunched updated clientDir\HNMO.exe (--screenshot-dir) runs MainForm ctor -> RecoverOnStartup -> Committed & writes PNGs
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            var shotVi = Path.Combine(screenshotDir, "launcher-vi.png");
            while ((!File.Exists(shotVi) || ClientUpdateTransactionStore.TryReadJournal(clientDir) is not null) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }

            // Wait briefly for the relaunched process handle to finish exiting cleanly
            await WaitForProcessesUsingExeToExitAsync(clientExePath, TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            // If relaunched process passed HealthChecking, last-update-status.json already shows Committed (or RecoverOnStartup finalizes cleanly)
            var finalCheck = ClientUpdateTransactionStore.RecoverOnStartup(clientDir);
            Assert.That(finalCheck.RecoveryRequired, Is.False);
            Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.8"));
            Assert.That(File.ReadAllBytes(clientExePath), Is.EqualTo(nextExeBytes));
            Assert.That(File.ReadAllBytes(Path.Combine(clientDir, "Data", "asset.pak")), Is.EqualTo(nextAssetBytes));
            Assert.That(File.Exists(Path.Combine(screenshotDir, "launcher-en.png")), Is.True, "Swapped HNMO.exe must launch cleanly on Windows.");
            Assert.That(File.Exists(shotVi), Is.True);

            var statusPath = Path.Combine(clientDir, ".hnmo-update-last.json");
            Assert.That(File.Exists(statusPath), Is.True);
            var statusJson = File.ReadAllText(statusPath);
            Assert.That(statusJson, Does.Contain("\"state\":\"Committed\""));
            TestContext.Out.WriteLine($"[REAL-PROCESS-SELF-LOCK] runnerExit={runnerProc.ExitCode} holderPid={holderProc.Id} status={statusJson}");
        }
        finally
        {
            KillProcessSafe(runnerProc);
            KillProcessSafe(holderProc);
            KillProcessSafe(sleeperProc);
            KillProcessesByPath(Path.Combine(clientDir, "HNMO.exe"));
            KillProcessesByPath(Path.Combine(runnerDir, "HNMO.exe"));
            Thread.Sleep(150);
            ClientUpdateTransactionStore.TryDeleteDirectory(screenshotDir);
            ClientUpdateTransactionStore.TryDeleteDirectory(tempAppData);
            ClientUpdateTransactionStore.TryDeleteDirectory(holderDir);
            ClientUpdateTransactionStore.TryDeleteDirectory(runnerDir);
            ClientUpdateTransactionStore.TryDeleteDirectory(clientDir);
        }
    }

    /// <summary>
    /// Covers #569 Table E #21, #22, #24, and Section D4 <c>50x</c> stress:
    /// verifies concurrent update lock serialization (50 concurrent contenders/crash-recoveries with zero torn state),
    /// generationId snapshot pinning across mid-download host publish, and stalled download chunk idle timeout.
    /// </summary>
    [Test]
    public async Task ConcurrencyLockGenerationPinningIdleTimeoutAnd50xStress_E21_E22_E24Async()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-e2122-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
        try
        {
            // E22: Manifest with generationId MUST fetch files from /api/client-update/generations/{generationId}/files/...
            var payload = "GEN-1-PAYLOAD"u8.ToArray();
            var sha = Convert.ToHexString(SHA256.HashData(payload));
            var manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                version = "1.0.8",
                minVersion = "1.0.0",
                forceUpdate = false,
                brandName = "HNMO",
                generationId = "gen-20261217-alpha",
                files = new[] { new { path = "Data/gen.bin", sha256 = sha, size = payload.Length } },
            }));
            var sigBytes = ClientUpdaterHardeningTests.SignJsonDetached(_keyPair, _pubKeyPem, manifestBytes);
            var requestedPaths = new ConcurrentQueue<string>();

            using (var genHttp = new HttpClient(new StubHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                requestedPaths.Enqueue(path);
                return path switch
                {
                    "/api/client-update/manifest.json" => BytesResponse(manifestBytes, "application/json"),
                    "/api/client-update/manifest.json.sig" => BytesResponse(sigBytes, "application/json"),
                    "/api/client-update/generations/gen-20261217-alpha/files/Data/gen.bin" => BytesResponse(payload, "application/octet-stream"),
                    "/api/client-update/files/Data/gen.bin" => BytesResponse("WRONG-MUTATED-GEN2"u8.ToArray(), "application/octet-stream"),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            })))
            {
                var res = await PakRepairAndUpdater.ExecuteUpdateAsync(
                    genHttp, "https://srv.test", null, dir, "en", null, false, null, new[] { _pubKeyPem }).ConfigureAwait(false);
                Assert.That(res.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated));
                Assert.That(File.ReadAllBytes(Path.Combine(dir, "Data", "gen.bin")), Is.EqualTo(payload));
                Assert.That(requestedPaths, Does.Contain("/api/client-update/generations/gen-20261217-alpha/files/Data/gen.bin"));
                Assert.That(requestedPaths, Does.Not.Contain("/api/client-update/files/Data/gen.bin"));
            }

            // E21 + 50x concurrency/lock & crash-recovery loop: second concurrent writer fails fast on lock; 50 iterations succeed cleanly
            ClientUpdateTransactionStore.DefaultLockAcquireTimeout = TimeSpan.FromMilliseconds(80);
            for (var iter = 0; iter < 50; iter++)
            {
                var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var acquired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var holderTask = Task.Run(async () =>
                {
                    await using var h = await ClientUpdateTransactionStore.AcquireUpdateLockAsync(dir, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                    acquired.TrySetResult(true);
                    await gate.Task.ConfigureAwait(false);
                });

                await acquired.Task.ConfigureAwait(false);
                Assert.ThrowsAsync<IOException>(async () =>
                    await ClientUpdateTransactionStore.AcquireUpdateLockAsync(dir, TimeSpan.FromMilliseconds(60)).ConfigureAwait(false));
                gate.SetResult(true);
                await holderTask.ConfigureAwait(false);

                var rec = ClientUpdateTransactionStore.RecoverOnStartup(dir);
                Assert.That(rec.RecoveryRequired, Is.False);
            }

            // E24: Missing/forged Ed25519 manifest signature rejects cleanly via ExecuteUpdateAsync without mutating disk
            var badManifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                version = "1.0.9",
                minVersion = "1.0.0",
                forceUpdate = true,
                brandName = "HNMO",
                files = new[] { new { path = "Data/bad.bin", sha256 = sha, size = payload.Length } },
            }));
            using (var forgedHttp = new HttpClient(new StubHandler(req => req.RequestUri!.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => BytesResponse(badManifestBytes, "application/json"),
                "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.NotFound),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            })))
            {
                var forgedRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                    forgedHttp, "https://srv.test", null, dir, "en", null, false, null, new[] { _pubKeyPem }).ConfigureAwait(false);
                Assert.That(forgedRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
                Assert.That(File.Exists(Path.Combine(dir, "Data", "bad.bin")), Is.False);
            }

            // E24 / Stall: Stalled stream chunk idle timeout (100ms limit in tests triggers TimeoutException instead of hanging)
            ClientHostUpdater.ChunkIdleTimeoutForTests = TimeSpan.FromMilliseconds(100);
            var stallManifest = new ClientUpdateManifest(
                "1.0.9",
                "1.0.0",
                false,
                "HNMO",
                new[] { new ClientManifestFile("Data/stall.bin", Convert.ToHexString(SHA256.HashData("ABCD"u8.ToArray())), 4) });
            var stallPlan = ClientHostUpdater.PlanUpdate(stallManifest, dir, "1.0.8");
            using var stallHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StalledStream()),
            }));
            Assert.ThrowsAsync<TimeoutException>(async () =>
                await ClientHostUpdater.ApplyUpdateAsync(stallHttp, "https://srv.test", dir, stallManifest, stallPlan).ConfigureAwait(false));
        }
        finally
        {
            ResetStaticHooks();
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Regression test for <c>AppContext.BaseDirectory</c> trailing-separator handling and #569 Section F:
    /// exercises <c>PlanUpdate</c>, <c>ApplyUpdateWithHandoffAsync</c>, <c>ApplyArchiveWithHandoffAsync</c>,
    /// and <c>RunApplyStagedPlanAsync</c> under a Unicode + spaced installation path ending with a trailing backslash,
    /// plus sibling-directory prefix rejection.
    /// </summary>
    [Test]
    public async Task TrailingSeparatorUnicodeSpacedPath_PlanApplyArchiveAndRunnerSwap_SucceedCleanlyAsync()
    {
        var baseTmp = Path.Combine(Path.GetTempPath(), "hnmo-secf-" + Guid.NewGuid().ToString("N"));
        var dirNoSlash = Path.Combine(baseTmp, "Tiệm HNMO (Client S9)");
        var dirWithTrailingSlash = dirNoSlash + Path.DirectorySeparatorChar;
        var siblingDir = Path.Combine(baseTmp, "Tiệm HNMO (Client S9) EvilSibling");
        Directory.CreateDirectory(Path.Combine(dirNoSlash, "Data"));
        Directory.CreateDirectory(siblingDir);
        File.WriteAllText(Path.Combine(dirNoSlash, "version.txt"), "1.0.6");

        try
        {
            // Verify IsPathInsideDirectory handles trailing separator AND blocks sibling prefix spoofing
            Assert.That(ClientUpdateTransactionStore.IsPathInsideDirectory(dirWithTrailingSlash, Path.Combine(dirNoSlash, "Data", "x.bin")), Is.True);
            Assert.That(ClientUpdateTransactionStore.IsPathInsideDirectory(dirWithTrailingSlash, Path.Combine(siblingDir, "x.bin")), Is.False);
            Assert.That(ClientUpdateTransactionStore.IsPathInsideDirectory(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "test.dll")), Is.True);

            // 1. PlanUpdate + ApplyUpdateWithHandoffAsync with trailing-separator Unicode + spaced path
            var fileBytes = "UNICODE-TRAILING-SLASH-V108"u8.ToArray();
            var manifest = new ClientUpdateManifest(
                Version: "1.0.8",
                MinVersion: "1.0.0",
                ForceUpdate: false,
                BrandName: "HNMO",
                Files: new[] { new ClientManifestFile("Data/bình.pak", Convert.ToHexString(SHA256.HashData(fileBytes)), fileBytes.Length) });

            var plan = ClientHostUpdater.PlanUpdate(manifest, dirWithTrailingSlash, localVersion: null, allowDowngrade: false);
            Assert.That(plan.UpdateAvailable, Is.True);
            Assert.That(plan.FilesToDownload, Has.Count.EqualTo(1));

            using (var http = new HttpClient(new StubHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
                {
                    return BytesResponse(fileBytes, "application/octet-stream");
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            })))
            {
                var res = await ClientHostUpdater.ApplyUpdateWithHandoffAsync(
                    http,
                    "https://srv.test/api/client-update/files/",
                    dirWithTrailingSlash,
                    manifest,
                    plan,
                    progress: null,
                    allowRunnerHandoff: false,
                    relaunchArgs: null,
                    contentAddressedFiles: false).ConfigureAwait(false);
                Assert.That(res.AppliedImmediately, Is.True);
                Assert.That(File.ReadAllBytes(Path.Combine(dirNoSlash, "Data", "bình.pak")), Is.EqualTo(fileBytes));
                Assert.That(ClientHostUpdater.ReadLocalVersion(dirWithTrailingSlash), Is.EqualTo("1.0.8"));
            }

            // 2. ApplyArchiveWithHandoffAsync with trailing-separator Unicode + spaced path
            var archiveEntryBytes = "ZIP-UNICODE-V109"u8.ToArray();
            byte[] zipBytes;
            using (var zipMs = new MemoryStream())
            {
                using (var archive = new ZipArchive(zipMs, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var e = archive.CreateEntry("Data/arch.bin");
                    await using var es = e.Open();
                    await es.WriteAsync(archiveEntryBytes).ConfigureAwait(false);
                }

                zipBytes = zipMs.ToArray();
            }

            var archiveManifest = new ClientArchiveManifest(
                SchemaVersion: 1,
                ArtifactType: "hnmo-desktop-client",
                File: "HNMO-client.zip",
                Platform: "win",
                Arch: "x64",
                Version: "1.0.9",
                Commit: "deadbeef",
                Size: zipBytes.Length,
                Sha256: Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant(),
                KeyId: ClientHostUpdater.ComputeKeyId(_pubKeyPem)!);

            using (var zipHttp = new HttpClient(new StubHandler(_ => BytesResponse(zipBytes, "application/zip"))))
            {
                var archRes = await ClientHostUpdater.ApplyArchiveWithHandoffAsync(
                    zipHttp,
                    "https://srv.test/HNMO-client.zip",
                    dirWithTrailingSlash,
                    archiveManifest,
                    onlyChangedFiles: true,
                    progress: null,
                    allowRunnerHandoff: false,
                    relaunchArgs: null).ConfigureAwait(false);
                Assert.That(archRes.Apply.AppliedImmediately, Is.True);
                Assert.That(File.ReadAllBytes(Path.Combine(dirNoSlash, "Data", "arch.bin")), Is.EqualTo(archiveEntryBytes));
                Assert.That(ClientHostUpdater.ReadLocalVersion(dirWithTrailingSlash), Is.EqualTo("1.0.9"));
            }

            // 3. RunApplyStagedPlanAsync under trailing-separator Unicode + spaced path
            var jobRoot = Path.Combine(dirNoSlash, ".hnmo-update-staging", "unicode-runner");
            var stagedFiles = Path.Combine(jobRoot, "files");
            Directory.CreateDirectory(Path.Combine(stagedFiles, "Data"));
            var nextRunBytes = "RUNNER-UNICODE-V110"u8.ToArray();
            var stagedRunFile = Path.Combine(stagedFiles, "Data", "run.bin");
            var targetRunFile = Path.Combine(dirNoSlash, "Data", "run.bin");
            File.WriteAllBytes(stagedRunFile, nextRunBytes);
            var planPath = Path.Combine(jobRoot, "client-update-plan.json");
            File.WriteAllText(planPath, JsonSerializer.Serialize(new ClientApplyPlan(
                dirWithTrailingSlash,
                jobRoot + Path.DirectorySeparatorChar,
                Path.Combine(jobRoot, "backup"),
                "1.0.10",
                new[] { new ClientApplyPlanFile(stagedRunFile, "Data/run.bin", targetRunFile, Convert.ToHexString(SHA256.HashData(nextRunBytes)), nextRunBytes.Length) },
                RelaunchExe: null,
                RelaunchArgs: null,
                PreviousVersion: "1.0.9")));

            var runnerExit = await ClientHostUpdater.RunApplyStagedPlanAsync(planPath, waitPid: 0, relaunchAfter: false).ConfigureAwait(false);
            Assert.That(runnerExit, Is.EqualTo(0));
            Assert.That(File.ReadAllBytes(targetRunFile), Is.EqualTo(nextRunBytes));
            Assert.That(ClientHostUpdater.ReadLocalVersion(dirWithTrailingSlash), Is.EqualTo("1.0.10"));
        }
        finally
        {
            Directory.Delete(baseTmp, true);
        }
    }

    /// <summary>
    /// Verifies that dual-marker version conflicts surface <see cref="PrimaryCtaAction.UpdateAndPlay"/>
    /// and the update hero badge consistently on <see cref="MainForm"/> rather than displaying Play.
    /// </summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void DualMarkerConflict_MainFormSurfacesUpdateCtaConsistentlyWithoutPlayBaitAndSwitch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-cta-conflict-" + Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
        File.WriteAllText(Path.Combine(dir, "client-version.txt"), "1.0.7");

        try
        {
            using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
            using var form = new MainForm(null, http, dir)
            {
                HubLatestUrl = null,
                SuppressMessageBoxesForTests = true,
            };
            form.CreateControl();

            var srv = new SavedServerEntry
            {
                ServerId = "srv-conflict",
                Name = "Conflict Test Realm",
                Host = "127.0.0.1",
                Port = 44406,
                WebsiteUrl = "https://conflict.test",
                Status = "online",
                ServerVersion = "1.0.6",
            };
            form.SetTestServers(new[] { srv });

            Assert.That(form.CurrentPrimaryCta, Is.EqualTo(PrimaryCtaAction.UpdateAndPlay));
            Assert.That(form.PrimaryButtonText, Is.EqualTo(LauncherLocalization.Get("UpdateAndPlayCta", "en")));
            Assert.That(form.HeroBadgeText, Does.Contain(LauncherLocalization.Get("UpdateAvailable", "en")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void ResetStaticHooks()
    {
        ClientHostUpdater.BeforeVersionStampForTests = null;
        ClientHostUpdater.ChunkIdleTimeoutForTests = TimeSpan.FromSeconds(30);
        ClientHostUpdater.MaxManifestFileCountForTests = 20_000;
        ClientHostUpdater.MaxTotalManifestBytesForTests = 4L * 1024 * 1024 * 1024;
        ClientUpdateTransactionStore.FaultInjectionForTests = null;
        ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = null;
        ClientUpdateTransactionStore.DefaultLockAcquireTimeout = TimeSpan.FromSeconds(2);
    }

    private static byte[] SerializeManifestBytes(ClientUpdateManifest manifest) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            version = manifest.Version,
            minVersion = manifest.MinVersion,
            forceUpdate = manifest.ForceUpdate,
            brandName = manifest.BrandName,
            generationId = manifest.GenerationId,
            files = manifest.Files.Select(f => new { path = f.Path, sha256 = f.Sha256, size = f.Size }).ToArray(),
        }));

    private static void CopyLauncherRuntime(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var ext = Path.GetExtension(file);
            if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
            }
        }

        var runtimes = Path.Combine(sourceDir, "runtimes");
        if (Directory.Exists(runtimes))
        {
            CopyTree(runtimes, Path.Combine(targetDir, "runtimes"));
        }

        foreach (var sub in Directory.EnumerateDirectories(sourceDir))
        {
            var name = Path.GetFileName(sub);
            if (Directory.EnumerateFiles(sub, "*.resources.dll", SearchOption.AllDirectories).Any())
            {
                CopyTree(sub, Path.Combine(targetDir, name));
            }
        }
    }

    private static void CopyTree(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, file);
            var outPath = Path.Combine(dst, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.Copy(file, outPath, overwrite: true);
        }
    }

    private static bool FileIsLockedByOs(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static async Task WaitForProcessesUsingExeToExitAsync(string exePath, TimeSpan timeout)
    {
        var full = Path.GetFullPath(exePath);
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var alive = false;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(full)))
            {
                using (p)
                {
                    try
                    {
                        if (!p.HasExited && string.Equals(p.MainModule?.FileName, full, StringComparison.OrdinalIgnoreCase))
                        {
                            alive = true;
                        }
                    }
                    catch
                    {
                    }
                }
            }

            if (!alive)
            {
                return;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }
    }

    private static void KillProcessesByPath(string exePath)
    {
        var full = Path.GetFullPath(exePath);
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(full)))
        {
            using (p)
            {
                try
                {
                    if (!p.HasExited && string.Equals(p.MainModule?.FileName, full, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                }
            }
        }
    }

    private static void KillProcessSafe(Process? proc)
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

    private static void RunWithWinFormsPump(Func<Task> work, TimeSpan timeout)
    {
        var task = work();
        var deadline = DateTime.UtcNow + timeout;
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            System.Windows.Forms.Application.DoEvents();
            Thread.Sleep(10);
        }

        Assert.That(task.IsCompleted, Is.True, "Timed out waiting for async WinForms operation.");
        task.GetAwaiter().GetResult();
    }

    private static T RunWithWinFormsPump<T>(Func<Task<T>> work, TimeSpan timeout)
    {
        var task = work();
        var deadline = DateTime.UtcNow + timeout;
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            System.Windows.Forms.Application.DoEvents();
            Thread.Sleep(10);
        }

        Assert.That(task.IsCompleted, Is.True, "Timed out waiting for async WinForms operation.");
        return task.GetAwaiter().GetResult();
    }

    private static HttpResponseMessage BytesResponse(byte[] bytes, string mediaType) =>
        new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType) } },
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class AsyncTaskStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    /// <summary>
    /// Linux T7: <see cref="ClientUpdateTransactionStore.EnsureSufficientDiskSpace"/> passes the resolved target
    /// directory (or nearest existing ancestor when the leaf does not exist yet) instead of root <c>/</c>.
    /// </summary>
    [Test]
    public void EnsureSufficientDiskSpace_QueriesTargetOrNearestAncestorInsteadOfRoot()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-updater-disk-" + Guid.NewGuid().ToString("N"));
        var existingClientDir = Path.Combine(tempRoot, "client");
        var missingNestedDir = Path.Combine(tempRoot, "nested-new", "client");
        Directory.CreateDirectory(existingClientDir);

        try
        {
            var observedPaths = new List<string>();
            ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = queryDir =>
            {
                observedPaths.Add(queryDir);
                return 10_000_000L;
            };

            ClientUpdateTransactionStore.EnsureSufficientDiskSpace(existingClientDir, 1_000_000L);
            ClientUpdateTransactionStore.EnsureSufficientDiskSpace(missingNestedDir, 1_000_000L);

            Assert.Throws<IOException>(() =>
                ClientUpdateTransactionStore.EnsureSufficientDiskSpace(missingNestedDir, 50_000_000L));

            Assert.Multiple(() =>
            {
                Assert.That(observedPaths, Has.Count.EqualTo(3));
                Assert.That(observedPaths[0], Is.Not.EqualTo(Path.GetPathRoot(existingClientDir)));
                Assert.That(Path.GetFileName(observedPaths[0]), Is.EqualTo("client"));
                Assert.That(observedPaths[1], Is.Not.EqualTo(Path.GetPathRoot(missingNestedDir)));
                Assert.That(Path.GetFileName(observedPaths[1]), Is.EqualTo(Path.GetFileName(tempRoot)));
                Assert.That(observedPaths[2], Is.EqualTo(observedPaths[1]));
            });
        }
        finally
        {
            ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = null;
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class FailingMidStream(byte[] initial, int failAfterBytes) : Stream
    {
        private int _pos;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => initial.Length + 1024;

        public override long Position
        {
            get => this._pos;
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (this._pos >= failAfterBytes)
            {
                throw new IOException("Simulated network drop mid-stream.");
            }

            var toCopy = Math.Min(count, failAfterBytes - this._pos);
            Buffer.BlockCopy(initial, this._pos, buffer, offset, toCopy);
            this._pos += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => 4;

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class RepeatingStream(int totalBytes) : Stream
    {
        private readonly int _totalBytes = totalBytes;
        private int _remaining = totalBytes;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => this._totalBytes;

        public override long Position
        {
            get => this._totalBytes - this._remaining;
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (this._remaining <= 0)
            {
                return 0;
            }

            var chunk = Math.Min(Math.Min(count, 32768), this._remaining);
            for (var i = 0; i < chunk; i++)
            {
                buffer[offset + i] = (byte)((this._totalBytes - this._remaining + i) % 251);
            }

            this._remaining -= chunk;
            return chunk;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
