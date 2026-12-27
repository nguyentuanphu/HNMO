// <copyright file="ControlV2RemoteActionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Tray;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>What a paired device may do with the players and this computer.</summary>
[TestFixture]
[NonParallelizable]
public class ControlV2RemoteActionsTests
{
    private const string Token = "test-remote-actions-token";

    private string _settingsPath = string.Empty;

    /// <summary>Only the chosen season gets the request, and a character who isn't online is no success.</summary>
    [Test]
    public Task KickingAsksOnlyTheChosenSeasonAsync() => this.RunAsync(async (client, calls) =>
    {
        using var kicked = await client.PostAsJsonAsync("/api/control/v2/kick-player", new { realm = "s9", playerName = " Hero ", reason = "x" });
        var answer = await kicked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(kicked.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(answer.GetProperty("kicked").GetBoolean(), Is.True);
            Assert.That(calls, Has.Count.EqualTo(1));
            Assert.That(calls.Single().Path, Does.EndWith("/kick"));
            Assert.That(calls.Single().Body.GetProperty("playerName").GetString(), Is.EqualTo("Hero"));
        });

        using var absent = await client.PostAsJsonAsync("/api/control/v2/kick-player", new { realm = "s9", playerName = "Nobody" });
        await AssertErrorAsync(absent, HttpStatusCode.NotFound, "player_not_online");
    });

    /// <summary>Requests which name nobody or a season which is off reach no season.</summary>
    [Test]
    public Task WrongRequestsReachNoSeasonAsync() => this.RunAsync(async (client, calls) =>
    {
        using var nobody = await client.PostAsJsonAsync("/api/control/v2/kick-player", new { realm = "s6", playerName = " " });
        await AssertErrorAsync(nobody, HttpStatusCode.BadRequest, "invalid_player");
        using var off = await client.PostAsJsonAsync("/api/control/v2/kick-player", new { realm = "classic", playerName = "Hero" });
        await AssertErrorAsync(off, HttpStatusCode.Conflict, "season_not_on");
        using var empty = await client.PostAsJsonAsync("/api/control/v2/broadcast", new { message = "\n" });
        await AssertErrorAsync(empty, HttpStatusCode.BadRequest, "invalid_message");
        using var tooLong = await client.PostAsJsonAsync("/api/control/v2/broadcast", new { message = new string('a', 161) });
        await AssertErrorAsync(tooLong, HttpStatusCode.BadRequest, "invalid_message");
        Assert.That(calls, Is.Empty);
    });

    /// <summary>A message goes to every season which is on, or to the chosen one.</summary>
    [Test]
    public Task MessagesReachAllSeasonsOrTheChosenOneAsync() => this.RunAsync(async (client, calls) =>
    {
        using var all = await client.PostAsJsonAsync("/api/control/v2/broadcast", new { message = "Bảo trì lúc 9 giờ" });
        var answer = await all.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(answer.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(answer.GetProperty("realms").EnumerateArray().Select(r => r.GetString()), Is.EquivalentTo(new[] { "s6", "s9" }));
            Assert.That(calls, Has.Count.EqualTo(2));
            Assert.That(calls.Select(c => c.Body.GetProperty("message").GetString()), Is.All.EqualTo("Bảo trì lúc 9 giờ"));
        });

        calls.Clear();
        using var one = await client.PostAsJsonAsync("/api/control/v2/broadcast", new { message = "Hi", realm = "s9" });
        Assert.That(one.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(calls, Has.Count.EqualTo(1));
    });

    /// <summary>A viewer changes nothing, and an operator doesn't change this computer.</summary>
    [Test]
    public Task TheRoleOfTheDeviceDecidesAsync() => this.RunAsync(async (client, calls) =>
    {
        foreach (var path in new[] { "kick-player", "broadcast", "autostart", "theme", "backups/encrypted-export", "realms/s9/visibility" })
        {
            using var response = await client.PostAsJsonAsync("/api/control/v2/" + path, new { realm = "s6", playerName = "Hero", message = "Hi", enabled = true, visible = false });
            await AssertErrorAsync(response, HttpStatusCode.Forbidden, "insufficient_role");
        }

        Assert.That(calls, Is.Empty);
    }, ControlDeviceRole.Viewer);

    /// <summary>A theme is kept with the other settings, shown in the status and used by the server launcher when the host set no own colours.</summary>
    /// <param name="hasOwnColour">Whether the host set an own colour.</param>
    [TestCase(false)]
    [TestCase(true)]
    public Task TheThemeIsKeptAndGivesWayToOwnColoursAsync(bool hasOwnColour) => this.RunAsync(async (client, _) =>
    {
        using var unknown = await client.PostAsJsonAsync("/api/control/v2/theme", new { theme = "pink" });
        await AssertErrorAsync(unknown, HttpStatusCode.BadRequest, "invalid_theme");
        using var response = await client.PostAsJsonAsync("/api/control/v2/theme", new { theme = "violet" });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var status = await client.GetFromJsonAsync<JsonElement>("/api/control/v2/status");
        var saved = HostSettingsStore.LoadToSave(this._settingsPath);
        Assert.Multiple(() =>
        {
            Assert.That(status.GetProperty("theme").GetString(), Is.EqualTo("violet"));
            Assert.That((saved.WindowTheme, saved.SeasonNineEnabled, saved.Brand.AccentColor), Is.EqualTo(("violet", true, hasOwnColour ? "#AA5500" : string.Empty)));
            Assert.That(HostWindowColours.Of(saved, Path.GetDirectoryName(this._settingsPath)).Accent, Is.EqualTo(hasOwnColour ? "#AA5500" : "#c4b5fd"));
            Assert.That(HostWindowColours.Of(new HostSettings(), null), Is.EqualTo(new ControlV2Brand(null, null, null, null)));
        });
    }, accent: hasOwnColour ? "#AA5500" : string.Empty);

    /// <summary>A device gets a fresh backup which only the recovery key opens, with the headers it checks; the key is in none of them.</summary>
    [Test]
    public async Task ADeviceGetsABackupWhichItCannotOpenAsync()
    {
        var previous = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        try
        {
            await this.RunAsync(async (client, _) =>
            {
                var save = Path.GetDirectoryName(this._settingsPath)!;
                using var without = await client.PostAsync("/api/control/v2/backups/encrypted-export", null);
                await AssertErrorAsync(without, HttpStatusCode.ServiceUnavailable, "backup_without_players");

                foreach (var old in Directory.GetFiles(Path.Combine(save, "backups")))
                {
                    File.Delete(old);
                }

                var dump = Path.Combine(save, "dump.tmp");
                File.WriteAllText(dump, "-- PostgreSQL database dump\n");
                var made = ControlOperations.CreateBackupZip(save, dump, isManual: true);
                Assert.That(made.IsEncrypted, Is.True);

                using var response = await client.PostAsJsonAsync("/api/control/v2/backups/encrypted-export", new { keyId = "old" });
                var file = await response.Content.ReadAsByteArrayAsync();
                var state = RemoteBackup.GetOrCreateKey(save);
                using var opened = new MemoryStream();
                RemoteBackup.Decrypt(new MemoryStream(file), opened, state.RecoveryKey);
                using var zip = new ZipArchive(opened);
                string Header(string name) => response.Headers.Concat(response.Content.Headers).Single(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value.Single();
                Assert.Multiple(() =>
                {
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(Header("x-backup-sha256"), Is.EqualTo(Convert.ToHexStringLower(SHA256.HashData(file))));
                    Assert.That(Header("x-backup-size-bytes"), Is.EqualTo(file.Length.ToString()));
                    Assert.That(Header("x-backup-key-id"), Is.EqualTo(RemoteBackup.GetKeyId(state.RecoveryKey)));
                    Assert.That(DateTimeOffset.Parse(Header("x-backup-created-utc")), Is.EqualTo(DateTimeOffset.UtcNow).Within(TimeSpan.FromMinutes(5)));
                    Assert.That(response.Headers.SelectMany(h => h.Value), Has.None.Contains(state.RecoveryKey));
                    Assert.That(zip.GetEntry("database.sql"), Is.Not.Null);
                    Assert.That(Directory.GetFiles(save, "remote-backup-export-*"), Is.Empty);
                });
            }, ControlDeviceRole.Operator);
        }
        finally
        {
            BackupCrypto.EnvKeyOverrideForTests = previous;
        }
    }

    /// <summary>Holds the export gate until the encrypted stream finishes so a second request cannot sweep its temp file mid-stream.</summary>
    [Test]
    public async Task ConcurrentEncryptedExport_HoldsLockUntilStreamCompletesAsync()
    {
        var previous = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var save = Directory.CreateTempSubdirectory("hnmo-export-gate-").FullName;
        try
        {
            var dump = Path.Combine(save, "dump.tmp");
            File.WriteAllText(dump, "-- PostgreSQL database dump\n");
            var created = ControlOperations.CreateBackupZip(save, dump, isManual: true);

            var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            var firstBodyEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirstBody = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstBuffer = new MemoryStream();
            var firstCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
            firstCtx.Response.Body = new BlockingWriteStream(firstBuffer, firstBodyEntered, releaseFirstBody);

            var firstResult = await RemoteBackupExport.SendAsync(
                firstCtx,
                save,
                () => null,
                _ => Task.FromResult(created),
                NullLogger.Instance);
            var firstStreamTask = firstResult.ExecuteAsync(firstCtx);

            // Wait until the response stream is actively being written out (not yet disposed).
            await firstBodyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(Directory.GetFiles(save, "remote-backup-export-*"), Has.Length.EqualTo(1));

            // A concurrent request must be refused (409 backup_in_progress) and must NOT delete the active temp file.
            var secondCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
            secondCtx.Response.Body = new MemoryStream();
            var secondResult = await RemoteBackupExport.SendAsync(
                secondCtx,
                save,
                () => null,
                _ => Task.FromResult(created),
                NullLogger.Instance);
            await secondResult.ExecuteAsync(secondCtx);
            Assert.That(secondCtx.Response.StatusCode, Is.EqualTo((int)HttpStatusCode.Conflict));
            Assert.That(Directory.GetFiles(save, "remote-backup-export-*"), Has.Length.EqualTo(1), "active temp file must survive overlapping call");

            // Finish first stream and verify cleanup + decryption + subsequent request works.
            releaseFirstBody.TrySetResult();
            await firstStreamTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(Directory.GetFiles(save, "remote-backup-export-*"), Is.Empty);

            var state = RemoteBackup.GetOrCreateKey(save);
            using var opened = new MemoryStream();
            RemoteBackup.Decrypt(new MemoryStream(firstBuffer.ToArray()), opened, state.RecoveryKey);
            using var zip = new ZipArchive(opened);
            Assert.That(zip.GetEntry("database.sql"), Is.Not.Null);

            var thirdCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
            var thirdBuffer = new MemoryStream();
            thirdCtx.Response.Body = thirdBuffer;
            var thirdResult = await RemoteBackupExport.SendAsync(
                thirdCtx,
                save,
                () => null,
                _ => Task.FromResult(created),
                NullLogger.Instance);
            await thirdResult.ExecuteAsync(thirdCtx);
            Assert.That(thirdCtx.Response.StatusCode, Is.EqualTo((int)HttpStatusCode.OK));
            Assert.That(thirdBuffer.Length, Is.GreaterThan(0));
            Assert.That(Directory.GetFiles(save, "remote-backup-export-*"), Is.Empty);
        }
        finally
        {
            BackupCrypto.EnvKeyOverrideForTests = previous;
            try
            {
                Directory.Delete(save, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class BlockingWriteStream(MemoryStream inner, TaskCompletionSource entered, TaskCompletionSource release) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            inner.Write(buffer, offset, count);
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            await inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Recovery key stays host-only (never sent to paired receivers), confirms saved state, and restores an .enc file on a fresh server only with the right key and an intact file.</summary>
    [Test]
    public async Task RecoveryKeyAndEncryptedRestoreEndpoints_EnforceHostOnlyAndDecryptProperlyAsync()
    {
        var previous = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var oldDir = Directory.CreateTempSubdirectory("hnmo-enc-src-");
        var freshDir = Directory.CreateTempSubdirectory("hnmo-enc-fresh-");
        try
        {
            File.WriteAllText(Path.Combine(oldDir.FullName, HostSettingsStore.FileName), """{"PublicAddress":"restored.example.test"}""");
            var oldInstallId = FolderIdentity.ReadOrCreateInstallId(oldDir.FullName);

            var options = new LauncherOptions
            {
                HostSetupToken = Token,
                SavePath = oldDir.FullName,
                SettingsFilePath = Path.Combine(oldDir.FullName, HostSettingsStore.FileName),
                WebPort = 8080,
                DatabasePort = 1,
                AdminUrl = "http://127.0.0.1:18095",
            };

            string recoveryKey;
            byte[] encBytes;

            // 1. Old server exposes recovery key ONLY to loopback host token, confirms saved, and exports encrypted .enc.
            {
                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Services.AddHttpClient();
                await using var oldApp = builder.Build();
                using var http = new HttpClient();
                ControlEndpoints.Map(oldApp, launcher: null, maintenance: null, options, oldDir.FullName, oldDir.FullName, http, NullLogger.Instance);
                await oldApp.StartAsync();
                try
                {
                    var address = oldApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                    var devices = new PairedDeviceStore(Path.Combine(oldDir.FullName, ControlOperations.PairedDevicesFileName));
                    var adminToken = devices.RedeemPairing(devices.StartPairing("Administrator").Code, "RemoteReceiver", "127.0.0.1").Device!.Token;

                    using var receiverClient = new HttpClient { BaseAddress = new Uri(address) };
                    receiverClient.DefaultRequestHeaders.Authorization = new("Bearer", adminToken);

                    // Paired remote Administrator must never obtain status, key, or confirm the recovery key.
                    using (var deniedStatus = await receiverClient.GetAsync("/api/control/remote-backup-key/status"))
                    {
                        Assert.That(deniedStatus.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                    }

                    using (var deniedGet = await receiverClient.GetAsync("/api/control/remote-backup-key"))
                    {
                        Assert.That(deniedGet.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                    }

                    using (var deniedPost = await receiverClient.PostAsJsonAsync("/api/control/remote-backup-key/saved", new { keyId = "any" }))
                    {
                        Assert.That(deniedPost.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                    }

                    // Loopback host token reads status (without key), then reveals key (recording keyless event) and confirms.
                    using var hostClient = new HttpClient { BaseAddress = new Uri(address) };
                    hostClient.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Token);

                    using (var statusRes = await hostClient.GetAsync("/api/control/remote-backup-key/status"))
                    {
                        Assert.That(statusRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                        var statusRaw = await statusRes.Content.ReadAsStringAsync();
                        Assert.That(statusRaw, Does.Not.Contain("\"key\""), "status endpoint must never return the secret key");
                        using var statusDoc = JsonDocument.Parse(statusRaw);
                        Assert.That(statusDoc.RootElement.GetProperty("saved").GetBoolean(), Is.False);
                    }

                    using var keyRes = await hostClient.GetAsync("/api/control/remote-backup-key");
                    Assert.That(keyRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    using var keyDoc = JsonDocument.Parse(await keyRes.Content.ReadAsStringAsync());
                    recoveryKey = keyDoc.RootElement.GetProperty("key").GetString()!;
                    var keyId = keyDoc.RootElement.GetProperty("keyId").GetString()!;
                    Assert.That(keyDoc.RootElement.GetProperty("saved").GetBoolean(), Is.False);
                    var eventsText = JsonSerializer.Serialize(HostRecentEvents.Snapshot(oldDir.FullName, 16));
                    Assert.That(eventsText, Does.Contain("Recovery key viewed").And.Not.Contain(recoveryKey));

                    using (var badConfirm = await hostClient.PostAsJsonAsync("/api/control/remote-backup-key/saved", new { keyId = "WRONGID" }))
                    {
                        Assert.That(badConfirm.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                    }

                    using (var okConfirm = await hostClient.PostAsJsonAsync("/api/control/remote-backup-key/saved", new { keyId }))
                    {
                        Assert.That(okConfirm.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    }

                    using var keyResAfter = await hostClient.GetAsync("/api/control/remote-backup-key/status");
                    using var keyDocAfter = JsonDocument.Parse(await keyResAfter.Content.ReadAsStringAsync());
                    Assert.That(keyDocAfter.RootElement.GetProperty("saved").GetBoolean(), Is.True);

                    // Create a backup archive and seal it as .enc with the recovery key.
                    var backup = ControlOperations.CreateBackupZip(oldDir.FullName, isManual: true);
                    var zipPath = Path.Combine(oldDir.FullName, "backups", backup.FileName);
                    var plainZip = BackupCrypto.Decrypt(File.ReadAllBytes(zipPath), BackupCrypto.TryResolveKey()!, BackupCrypto.BackupZipContext);
                    using var encMs = new MemoryStream();
                    RemoteBackup.Encrypt(new MemoryStream(plainZip), encMs, recoveryKey);
                    encBytes = encMs.ToArray();
                }
                finally
                {
                    await oldApp.StopAsync();
                }
            }

            // 2. Fresh computer without any data restores using /api/control/backups/import-encrypted + /api/control/restore.
            {
                var freshOptions = new LauncherOptions
                {
                    HostSetupToken = Token,
                    SavePath = freshDir.FullName,
                    SettingsFilePath = Path.Combine(freshDir.FullName, HostSettingsStore.FileName),
                    WebPort = 8080,
                    DatabasePort = 1,
                    AdminUrl = "http://127.0.0.1:18095",
                };
                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Services.AddHttpClient();
                await using var freshApp = builder.Build();
                using var http = new HttpClient();
                ControlEndpoints.Map(freshApp, launcher: null, maintenance: null, freshOptions, freshDir.FullName, freshDir.FullName, http, NullLogger.Instance);
                await freshApp.StartAsync();
                var prevDiskHook = ControlEndpoints.FreeDiskBytesForTests;
                try
                {
                    var address = freshApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                    using var hostClient = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromMinutes(5) };
                    hostClient.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Token);

                    static MultipartFormDataContent MakeForm(byte[] fileBytes, string key)
                    {
                        var form = new MultipartFormDataContent();
                        form.Add(new StringContent(key), "recoveryKey");
                        form.Add(new ByteArrayContent(fileBytes), "file", "hnmo-backup.enc");
                        return form;
                    }

                    // Wrong key -> 400 encryptedBackupDecryptFailed, nothing written.
                    var wrongKey = RemoteBackup.GetOrCreateKey(Directory.CreateDirectory(Path.Combine(oldDir.FullName, "other")).FullName).RecoveryKey;
                    using (var form = MakeForm(encBytes, wrongKey))
                    using (var res = await hostClient.PostAsync("/api/control/backups/import-encrypted", form))
                    {
                        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                        Assert.That(await res.Content.ReadAsStringAsync(), Does.Contain("encryptedBackupDecryptFailed"));
                        Assert.That(ControlOperations.ListBackups(freshDir.FullName), Is.Empty);
                    }

                    // Cut / truncated .enc -> 400 encryptedBackupDecryptFailed, nothing written.
                    using (var form = MakeForm(encBytes[..^24], recoveryKey))
                    using (var res = await hostClient.PostAsync("/api/control/backups/import-encrypted", form))
                    {
                        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                        Assert.That(await res.Content.ReadAsStringAsync(), Does.Contain("encryptedBackupDecryptFailed"));
                        Assert.That(ControlOperations.ListBackups(freshDir.FullName), Is.Empty);
                    }

                    // Insufficient free disk space -> 507 insufficientDiskSpace with bilingual sentence before touching disk.
                    ControlEndpoints.FreeDiskBytesForTests = _ => 1024 * 1024;
                    using (var form = MakeForm(encBytes, recoveryKey))
                    using (var res = await hostClient.PostAsync("/api/control/backups/import-encrypted", form))
                    {
                        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.InsufficientStorage));
                        var errJson = await res.Content.ReadAsStringAsync();
                        Assert.That(errJson, Does.Contain("insufficientDiskSpace").And.Contain("free disk space").And.Contain("dung lượng trống"));
                    }
                    ControlEndpoints.FreeDiskBytesForTests = prevDiskHook;

                    // Real >256 MB random-bytes .enc streams straight to disk and imports cleanly with no 256 MB cap.
                    var largeZipPath = Path.Combine(oldDir.FullName, "large-260mb.zip");
                    var largeEncPath = Path.Combine(oldDir.FullName, "large-260mb.enc");
                    using (var zip = System.IO.Compression.ZipFile.Open(largeZipPath, System.IO.Compression.ZipArchiveMode.Create))
                    {
                        var entry = zip.CreateEntry("save/random-payload.bin", System.IO.Compression.CompressionLevel.NoCompression);
                        using var es = entry.Open();
                        var chunk = new byte[1024 * 1024];
                        System.Security.Cryptography.RandomNumberGenerator.Fill(chunk);
                        for (var mb = 0; mb < 260; mb++)
                        {
                            es.Write(chunk, 0, chunk.Length);
                        }
                    }

                    using (var zs = File.OpenRead(largeZipPath))
                    using (var es = File.Create(largeEncPath))
                    {
                        RemoteBackup.Encrypt(zs, es, recoveryKey);
                    }
                    Assert.That(new FileInfo(largeEncPath).Length, Is.GreaterThan(268_435_456L), "encrypted test file must exceed 256 MB");

                    using (var encStream = File.OpenRead(largeEncPath))
                    {
                        var largeForm = new MultipartFormDataContent();
                        largeForm.Add(new StringContent(recoveryKey), "recoveryKey");
                        var fileContent = new StreamContent(encStream, 81_920);
                        fileContent.Headers.ContentLength = encStream.Length;
                        largeForm.Add(fileContent, "file", "large-260mb.enc");
                        using var largeRes = await hostClient.PostAsync("/api/control/backups/import-encrypted", largeForm);
                        Assert.That(largeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                        using var largeDoc = JsonDocument.Parse(await largeRes.Content.ReadAsStringAsync());
                        Assert.That(largeDoc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
                        var largeImported = largeDoc.RootElement.GetProperty("fileName").GetString()!;
                        var largeStagedPath = Path.Combine(freshDir.FullName, "backups", largeImported);
                        if (File.Exists(largeStagedPath))
                        {
                            File.Delete(largeStagedPath);
                        }
                    }

                    File.Delete(largeZipPath);
                    File.Delete(largeEncPath);

                    // Right key -> 200 OK, staged for restore, and restore brings back settings + installId.
                    string importedFile;
                    using (var form = MakeForm(encBytes, recoveryKey))
                    using (var res = await hostClient.PostAsync("/api/control/backups/import-encrypted", form))
                    {
                        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                        Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
                        Assert.That(doc.RootElement.GetProperty("fromOtherFolder").GetBoolean(), Is.True);
                        importedFile = doc.RootElement.GetProperty("fileName").GetString()!;
                    }

                    using var restoreRes = await hostClient.PostAsJsonAsync("/api/control/restore", new { fileName = importedFile, installId = "takeBackup" });
                    Assert.That(restoreRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(File.ReadAllText(Path.Combine(freshDir.FullName, HostSettingsStore.FileName)), Does.Contain("restored.example.test"));
                    Assert.That(FolderIdentity.ReadInstallId(freshDir.FullName), Is.EqualTo(oldInstallId));
                }
                finally
                {
                    ControlEndpoints.FreeDiskBytesForTests = prevDiskHook;
                    await freshApp.StopAsync();
                }
            }
        }
        finally
        {
            BackupCrypto.EnvKeyOverrideForTests = previous;
            foreach (var d in new[] { oldDir, freshDir })
            {
                try
                {
                    if (d.Exists)
                    {
                        d.Delete(recursive: true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }
    }

    /// <summary>An Operator can hide a season from players and HVR without disabling or locking host controls.</summary>
    [Test]
    public Task SeasonVisibility_UpdatesStatusWithoutLockingHostControlsAsync() => this.RunAsync(async (client, calls) =>
    {
        using var badRealm = await client.PostAsJsonAsync("/api/control/v2/realms/s99/visibility", new { visible = false });
        await AssertErrorAsync(badRealm, HttpStatusCode.BadRequest, "invalid_realm");

        using var badVisible = await client.PostAsJsonAsync("/api/control/v2/realms/s9/visibility", new { visible = "no" });
        await AssertErrorAsync(badVisible, HttpStatusCode.BadRequest, "invalid_visibility");

        using var hideResp = await client.PostAsJsonAsync("/api/control/v2/realms/s9/visibility", new { visible = false });
        Assert.That(hideResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var hideJson = await hideResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(hideJson.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(hideJson.GetProperty("realm").GetString(), Is.EqualTo("s9"));
            Assert.That(hideJson.GetProperty("visible").GetBoolean(), Is.False);
        });

        var status = await client.GetFromJsonAsync<JsonElement>("/api/control/v2/status");
        var realms = status.GetProperty("realms").EnumerateArray().ToDictionary(r => r.GetProperty("realm").GetString()!, r => r);
        Assert.Multiple(() =>
        {
            Assert.That(realms["s6"].GetProperty("visible").GetBoolean(), Is.True);
            Assert.That(realms["s9"].GetProperty("visible").GetBoolean(), Is.False);
            Assert.That(realms["s9"].GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(realms["arena"].GetProperty("visible").GetBoolean(), Is.True);
            Assert.That(realms["classic"].GetProperty("visible").GetBoolean(), Is.True);
        });

        var saved = HostSettingsStore.LoadToSave(this._settingsPath);
        Assert.Multiple(() =>
        {
            Assert.That(saved.IsSeasonVisible("s9"), Is.False);
            Assert.That(saved.SeasonNineEnabled, Is.True);
        });

        // Cannot hide the last visible enabled season while s9 is already hidden.
        using var lastHide = await client.PostAsJsonAsync("/api/control/v2/realms/s6/visibility", new { visible = false });
        await AssertErrorAsync(lastHide, HttpStatusCode.Conflict, "last_visible_season");

        // Nor can the last visible enabled season be switched OFF while remaining enabled seasons stay hidden.
        var admission = new HNMO.Integrity.SeasonAdmissionService(
            Path.GetDirectoryName(this._settingsPath)!,
            linkStatusReader: () => new HNMO.Interfaces.HostHubLinkStatus(true, "ho***@example.test", "acc", ["google"], DateTimeOffset.UtcNow, "Linked"));
        var switchOffLastVisible = await HostWindowSupport.ApplyAsync(
            this._settingsPath,
            "s6",
            enabled: false,
            admission,
            () => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "s6", "s9" },
            seasonNineDataAvailable: true,
            sync: null,
            CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(switchOffLastVisible.Allowed, Is.False);
            Assert.That(switchOffLastVisible.StatusCode, Is.EqualTo(409));
            Assert.That(switchOffLastVisible.ReasonKey, Is.EqualTo(HostSettings.LastVisibleSeasonErrorKey));
            Assert.That(switchOffLastVisible.ReasonEn, Is.EqualTo(HostSettings.LastVisibleSeasonMessageEn));
        });

        // Host controls (e.g. broadcast to hidden season) still work when hidden from players.
        using var broadcast = await client.PostAsJsonAsync("/api/control/v2/broadcast", new { message = "Staff check", realm = "s9" });
        Assert.That(broadcast.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(calls, Has.Count.EqualTo(1));

        using var showResp = await client.PostAsJsonAsync("/api/control/v2/realms/s9/visibility", new { visible = true });
        Assert.That(showResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var shownStatus = await client.GetFromJsonAsync<JsonElement>("/api/control/v2/status");
        var s9Shown = shownStatus.GetProperty("realms").EnumerateArray().First(r => r.GetProperty("realm").GetString() == "s9");
        Assert.That(s9Shown.GetProperty("visible").GetBoolean(), Is.True);
    }, ControlDeviceRole.Operator);

    /// <summary>Verifies crashState and faults detect real failures, scrub filesystem paths, and ignore stale shutdown failures once healthy.</summary>
    [Test]
    public void CrashStateAndFaults_DetectFaultsAndScrubPaths()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-v2-faults-");
        try
        {
            BackupAlarm.Failed(dir.FullName, automatic: true, DateTimeOffset.UtcNow);
            var options = new LauncherOptions { SavePath = dir.FullName, SeasonNineEnabled = true, SeasonNineDataAvailable = false };
            var settings = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true };
            var realms = new[]
            {
                new ControlV2RealmStatus("s6", "Season 6.3", true, true, true, true, "ready", 0, 44406, 8095),
                new ControlV2RealmStatus("s9", "Season 9", true, false, false, false, "failed", 0, 44506, 8096),
                new ControlV2RealmStatus("arena", "Arena", false, false, false, false, "off", 0, 44606, 8097),
                new ControlV2RealmStatus("classic", "Classic 0.97d", false, false, false, false, "off", 0, 44706, 8098),
            };
            var sampleWinPath = string.Concat("C:", "\\SecretFolder\\HNMO\\save\\server.exe");
            var samplePosixPath = string.Concat("/", "home", "/testuser/hnmo");
            var incidents = new[]
            {
                new CrashIncident
                {
                    Id = "c1",
                    OccurredAtUtc = DateTimeOffset.UtcNow.AddMinutes(-2),
                    ExitCode = -1,
                    SummaryEn = $"Crashed in {sampleWinPath} and {samplePosixPath}",
                    SummaryVi = $"Lỗi tại {sampleWinPath}",
                    Acknowledged = false,
                },
            };

            var (crashState, faults) = ControlV2Endpoints.BuildCrashStateAndFaults(
                healthy: false,
                options,
                settings,
                launcher: null,
                dir.FullName,
                new ControlV2DiskSummary(500_000_000, 100_000_000_000, 10_000_000, LowDiskWarning: true),
                realms,
                sharedHost: null,
                incidents,
                probePortOwners: false);

            Assert.Multiple(() =>
            {
                Assert.That(crashState.Crashed, Is.True);
                Assert.That(crashState.ReasonCode, Is.EqualTo("REALM_FAILED"));
                Assert.That(crashState.MessageEn, Is.Not.Null.And.Not.Empty);
                Assert.That(crashState.MessageVi, Is.Not.Null.And.Not.Empty);
                Assert.That(faults.Select(f => f.Code), Is.SupersetOf(new[] { "LOW_DISK_SPACE", "BACKUP_FAILED", "MISSING_DATA_S9", "REALM_FAILED" }));
                Assert.That(faults.All(f => !string.IsNullOrWhiteSpace(f.MessageEn) && !string.IsNullOrWhiteSpace(f.MessageVi)), Is.True);
                Assert.That(ControlV2Endpoints.ScrubDiskPaths(incidents[0].SummaryEn), Does.Not.Contain("SecretFolder").And.Not.Contain("testuser"));
            });

            var healthyRealms = new[]
            {
                new ControlV2RealmStatus("s6", "Season 6.3", true, true, true, true, "ready", 1, 44406, 8095),
                new ControlV2RealmStatus("s9", "Season 9", false, false, false, false, "off", 0, 44506, 8096),
                new ControlV2RealmStatus("arena", "Arena", false, false, false, false, "off", 0, 44606, 8097),
                new ControlV2RealmStatus("classic", "Classic 0.97d", false, false, false, false, "off", 0, 44706, 8098),
            };
            var cleanDir = Path.Combine(dir.FullName, "clean");
            Directory.CreateDirectory(cleanDir);
            File.WriteAllText(
                Path.Combine(cleanDir, "last-shutdown.json"),
                """{"Ok":false,"State":"failed","RealmsSaved":true,"AllRealmsExited":true,"DatabaseStopped":false,"Error":"postgres stopped abnormally","SummaryEn":"Database stopped unexpectedly.","SummaryVi":"Cơ sở dữ liệu dừng đột ngột.","CompletedUtc":"2026-12-26T00:00:00Z"}""");

            // While unhealthy, the failed last-shutdown.json surfaces as crashed + fault.
            var (unhealthyCrash, unhealthyFaults) = ControlV2Endpoints.BuildCrashStateAndFaults(
                healthy: false,
                new LauncherOptions { SavePath = cleanDir, SeasonNineEnabled = false, SeasonNineDataAvailable = true },
                new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false },
                launcher: null,
                cleanDir,
                new ControlV2DiskSummary(50_000_000_000, 100_000_000_000, 10_000_000, LowDiskWarning: false),
                [new ControlV2RealmStatus("s6", "Season 6.3", true, false, false, false, "stopped", 0, 44406, 8095)],
                sharedHost: null,
                [],
                probePortOwners: false);
            Assert.Multiple(() =>
            {
                Assert.That(unhealthyCrash.Crashed, Is.True);
                Assert.That(unhealthyCrash.ReasonCode, Is.EqualTo("DB_START_FAILED"));
                Assert.That(unhealthyFaults.Select(f => f.Code), Contains.Item("DB_START_FAILED"));
            });

            // Once HNMO is healthy again, that old last-shutdown.json must not report crashed or any fault.
            var (healthyCrash, healthyFaults) = ControlV2Endpoints.BuildCrashStateAndFaults(
                healthy: true,
                new LauncherOptions { SavePath = cleanDir, SeasonNineEnabled = false, SeasonNineDataAvailable = true },
                new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false },
                launcher: null,
                cleanDir,
                new ControlV2DiskSummary(50_000_000_000, 100_000_000_000, 10_000_000, LowDiskWarning: false),
                healthyRealms,
                sharedHost: null,
                [],
                probePortOwners: false);
            Assert.Multiple(() =>
            {
                Assert.That(healthyCrash.Crashed, Is.False);
                Assert.That(healthyFaults, Is.Empty);
            });
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>The look at the ports says what answers here, and never claims a look from the internet.</summary>
    [Test]
    public async Task TheLookAtThePortsSaysWhatWasTestedAsync()
    {
        using var open = new TcpListener(IPAddress.Loopback, 0);
        open.Start();
        using var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var openPort = ((IPEndPoint)open.LocalEndpoint).Port;
        var closedPort = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();

        var local = await ControlV2RemoteActions.CheckConnectionAsync(false, openPort, [("Season 6.3", openPort), ("Season 9", closedPort)], CancellationToken.None);
        var external = await ControlV2RemoteActions.CheckConnectionAsync(true, openPort, [("Season 6.3", openPort)], CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(local.Ok, Is.False);
            Assert.That(local.Tested, Is.True);
            Assert.That(local.Website.Ok, Is.True);
            Assert.That(local.ClientPorts.Select(p => p.BlockedAt), Is.EqualTo(new[] { "none", "closed" }));
            Assert.That(external.Ok, Is.False);
            Assert.That(external.Tested, Is.False);
            Assert.That(external.NotTestedReasonVi, Is.Not.Empty);
        });
    }

    /// <summary>The status carries the colours of the host, and the start with the computer.</summary>
    [Test]
    public Task TheStatusCarriesTheColoursOfTheHostAsync() => this.RunAsync(async (client, _) =>
    {
        var status = await client.GetFromJsonAsync<JsonElement>("/api/control/v2/status");
        Assert.Multiple(() =>
        {
            Assert.That(status.GetProperty("brand").GetProperty("accent").GetString(), Is.EqualTo("#AA5500"));
            Assert.That(status.GetProperty("brand").GetProperty("surface").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(status.GetProperty("autostartEnabled").ValueKind, Is.AnyOf(JsonValueKind.True, JsonValueKind.False));
        });
    });

    /// <summary>The host window shows what another device did in the language of the host.</summary>
    /// <param name="message">The recorded event.</param>
    [TestCase("A message was sent to the players from another device.")]
    [TestCase("Hero was disconnected from another device.")]
    [TestCase("Weekend boost (2x EXP) enabled.")]
    public void TheEventsAreTranslated(string message)
        => Assert.That(TrayState.FormatRecentActivityLine(message, "vi"), Is.Not.EqualTo(message));

    /// <summary>
    /// Linux T7: <see cref="ControlEndpoints.TryGetAvailableFreeDiskBytes"/> queries the save directory (or nearest
    /// existing ancestor) rather than <c>Path.GetPathRoot</c> (<c>/</c> on Linux) so mounted volumes are measured accurately.
    /// </summary>
    [Test]
    public void TryGetAvailableFreeDiskBytes_QueriesSaveDirectoryOrNearestAncestorInsteadOfRoot()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-ctrl-disk-" + Guid.NewGuid().ToString("N"));
        var existingSave = Path.Combine(tempRoot, "save");
        var missingNestedSave = Path.Combine(tempRoot, "not-created-yet", "save");
        Directory.CreateDirectory(existingSave);

        try
        {
            var probed = new List<string>();
            var okExisting = ControlEndpoints.TryGetAvailableFreeDiskBytes(
                existingSave,
                out var existingFree,
                queryDir =>
                {
                    probed.Add(queryDir);
                    return (true, 100_000_000_000L, 12_345_678L);
                });
            var okNested = ControlEndpoints.TryGetAvailableFreeDiskBytes(
                missingNestedSave,
                out var nestedFree,
                queryDir =>
                {
                    probed.Add(queryDir);
                    return (true, 100_000_000_000L, 23_456_789L);
                });
            var okLive = ControlEndpoints.TryGetAvailableFreeDiskBytes(missingNestedSave, out var liveFree);

            Assert.Multiple(() =>
            {
                Assert.That(okExisting, Is.True);
                Assert.That(existingFree, Is.EqualTo(12_345_678L));
                Assert.That(okNested, Is.True);
                Assert.That(nestedFree, Is.EqualTo(23_456_789L));
                Assert.That(okLive, Is.True);
                Assert.That(liveFree, Is.GreaterThan(0L));
                Assert.That(probed, Has.Count.EqualTo(2));
                Assert.That(probed[0], Is.Not.EqualTo(Path.GetPathRoot(existingSave)));
                Assert.That(Path.GetFileName(probed[0]), Is.EqualTo("save"));
                Assert.That(probed[1], Is.Not.EqualTo(Path.GetPathRoot(missingNestedSave)));
                Assert.That(Path.GetFileName(probed[1]), Is.EqualTo(Path.GetFileName(tempRoot)));
            });
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string error)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(status));
            Assert.That(body.GetProperty("error").GetString(), Is.EqualTo(error));
            Assert.That(body.GetProperty("messageVi").GetString(), Is.Not.Empty);
        });
    }

    private async Task RunAsync(Func<HttpClient, ConcurrentBag<(string Path, JsonElement Body)>, Task> test, ControlDeviceRole? role = null, string accent = "#AA5500")
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-remote-actions-");
        try
        {
            var settingsPath = Path.Combine(dir.FullName, HostSettingsStore.FileName);
            this._settingsPath = settingsPath;
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
                Brand = new HostBrandSettings { AccentColor = accent },
            }));
            var options = new LauncherOptions
            {
                HostSetupToken = Token,
                SavePath = dir.FullName,
                SettingsFilePath = settingsPath,
                WebPort = 8080,
                DatabasePort = 1,
                AdminUrl = "http://127.0.0.1:18095",
            };
            var calls = new ConcurrentBag<(string Path, JsonElement Body)>();
            using var http = new HttpClient(new SeasonStub(calls));
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            await using var app = builder.Build();
            var updater = new HnmoUpdater(dir.FullName, dir.FullName, 8080, 18095, app.Services.GetRequiredService<IHttpClientFactory>(), NullLogger.Instance);
            var devices = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            ControlV2Endpoints.Map(app, launcher: null, options, dir.FullName, dir.FullName, http, updater, readiness: null, devices, () => null, NullLogger.Instance);
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                if (role is { } wanted)
                {
                    var device = devices.RedeemPairing(devices.StartPairing(PairedDeviceStore.RoleName(wanted)).Code, "Phone", "127.0.0.1").Device!;
                    client.DefaultRequestHeaders.Authorization = new("Bearer", device.Token);
                }
                else
                {
                    client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Token);
                }

                await test(client, calls);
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

    private sealed class SeasonStub(ConcurrentBag<(string Path, JsonElement Body)> calls) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = "{\"ok\":true}";
            if (request.Method == HttpMethod.Post)
            {
                var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
                calls.Add((request.RequestUri!.AbsolutePath, body));
                if (request.RequestUri.AbsolutePath.EndsWith("/kick", StringComparison.Ordinal))
                {
                    answer = body.GetProperty("playerName").GetString() == "Hero" ? "{\"ok\":true,\"kicked\":true}" : "{\"ok\":true,\"kicked\":false}";
                }
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
