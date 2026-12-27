// <copyright file="EncryptedBackupRestoreCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies encrypted backup restore entry reachability on fresh uninstalled Setup / ServerControl pages
/// and the full EN/VI upload, error, origin-choice, and restore flow.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EncryptedBackupRestoreCardTests
{
    private CultureInfo? _prevUi;
    private CultureInfo? _prevCulture;
    private Func<string?>? _prevCardUrl;
    private Func<string?>? _prevCardToken;
    private Func<string?>? _prevControlUrl;
    private Func<string?>? _prevControlToken;

    /// <summary>Captures static URL/token hooks and UI culture.</summary>
    [SetUp]
    public void SetUp()
    {
        this._prevUi = CultureInfo.CurrentUICulture;
        this._prevCulture = CultureInfo.CurrentCulture;
        this._prevCardUrl = EncryptedBackupRestoreCard.LauncherUrlForTests;
        this._prevCardToken = EncryptedBackupRestoreCard.HostTokenForTests;
        this._prevControlUrl = ServerControl.LauncherUrlForTests;
        this._prevControlToken = ServerControl.HostTokenForTests;
    }

    /// <summary>Restores static hooks and culture.</summary>
    [TearDown]
    public void TearDown()
    {
        EncryptedBackupRestoreCard.LauncherUrlForTests = this._prevCardUrl;
        EncryptedBackupRestoreCard.HostTokenForTests = this._prevCardToken;
        ServerControl.LauncherUrlForTests = this._prevControlUrl;
        ServerControl.HostTokenForTests = this._prevControlToken;
        CultureInfo.CurrentUICulture = this._prevUi!;
        CultureInfo.CurrentCulture = this._prevCulture!;
    }

    /// <summary>Fresh uninstalled Setup page shows the encrypted backup restore entry in EN and VI before any database exists.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void FreshUninstalledSetup_ShowsRestoreFromEncryptedBackupEntry(string cultureName)
    {
        SetCulture(cultureName);
        EncryptedBackupRestoreCard.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        EncryptedBackupRestoreCard.HostTokenForTests = () => "host-tok";

        var dbProvider = new Mock<IMigratableDatabaseContextProvider>();
        dbProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        dbProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

        using var plugInServices = new ServiceCollection().AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).BuildServiceProvider();
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, plugInServices, null);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddLogging();
        bunit.Services.AddSingleton(new SetupService(dbProvider.Object, plugInManager));
        bunit.Services.AddSingleton(Mock.Of<IBackupService>());
        bunit.Services.AddSingleton(Mock.Of<IDatabaseSnapshotService>());
        bunit.ComponentFactories.AddStub<Breadcrumb>();
        bunit.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = bunit.Render<Setup>();

        var expectedText = cultureName == "vi" ? "Khôi phục từ bản sao lưu mã hóa" : "Restore from encrypted backup";
        Assert.That(cut.Find("#encrypted-backup-restore-card").TextContent, Does.Contain(expectedText));
        Assert.That(cut.Find("#btn-restore-encrypted-submit").TextContent, Does.Contain(expectedText));
    }

    /// <summary>EncryptedBackupRestoreCard rejects bad keys, surfaces server decrypt errors cleanly, and restores with origin confirmation.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <returns>Async test task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task CardFlow_HandlesWrongKeyCutErrorAndRightKeyRestoreAsync(string cultureName)
    {
        SetCulture(cultureName);
        EncryptedBackupRestoreCard.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        EncryptedBackupRestoreCard.HostTokenForTests = () => "never-leak-restore-token";

        const string validKey = "2345-6789-ABCD-EFGH-JKLM-NPQR-STVW-XYZ2";
        var failFirstAttempt = true;
        string? restoredFile = null;
        string? restoredInstallId = null;
        var callbackCount = 0;

        using var client = new HttpClient(new StubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/control/backups/import-encrypted" && req.Method == HttpMethod.Post)
            {
                if (failFirstAttempt)
                {
                    failFirstAttempt = false;
                    return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent(
                            JsonSerializer.Serialize(new
                            {
                                ok = false,
                                messageKey = "encryptedBackupDecryptFailed",
                                messageEn = "Could not open this encrypted backup. Check that the recovery key is right and the file is complete.",
                                messageVi = "Không thể mở bản sao lưu mã hóa này. Hãy kiểm tra lại khóa khôi phục và bảo đảm tệp không bị cắt dở.",
                            }),
                            Encoding.UTF8,
                            "application/json"),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            ok = true,
                            fileName = "hnmo-backup-20261227-060000.zip",
                            fromOtherFolder = true,
                            backupHasInstallId = true,
                            thisFolderHasInstallId = false,
                            isLegacyUnverified = false,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            if (path == "/api/control/restore" && req.Method == HttpMethod.Post)
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(body);
                restoredFile = doc.RootElement.GetProperty("fileName").GetString();
                restoredInstallId = doc.RootElement.GetProperty("installId").GetString();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddLogging();
        bunit.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = bunit.Render<EncryptedBackupRestoreCard>(p => p
            .Add(c => c.Client, client)
            .Add(c => c.OnRestored, () => { callbackCount++; return Task.CompletedTask; }));

        var inputFile = cut.FindComponent<InputFile>();
        inputFile.UploadFiles(InputFileContent.CreateFromText("fake-enc-payload", "hnmo-backup.enc"));

        // Invalid key format caught client-side before sending.
        cut.Find("#encrypted-restore-key").Change("not-a-key");
        await cut.InvokeAsync(() => cut.Find("#btn-restore-encrypted-submit").Click());
        Assert.That(cut.Find("#encrypted-restore-error").TextContent, Is.Not.Empty);

        // Wrong key or cut file returned by bridge shows localized EN/VI error.
        cut.Find("#encrypted-restore-key").Change(validKey);
        await cut.InvokeAsync(() => cut.Find("#btn-restore-encrypted-submit").Click());
        cut.WaitForAssertion(() =>
        {
            var err = cut.Find("#encrypted-restore-error").TextContent;
            if (cultureName == "vi")
            {
                Assert.That(err, Does.Contain("Không thể mở bản sao lưu mã hóa"));
            }
            else
            {
                Assert.That(err, Does.Contain("Could not open this encrypted backup"));
            }
        });

        // Intact file + right key shows origin choice on fresh folder, and takeBackup triggers restore + OnRestored.
        await cut.InvokeAsync(() => cut.Find("#btn-restore-encrypted-submit").Click());
        cut.WaitForAssertion(() => Assert.That(cut.Find("#encrypted-restore-origin-choice"), Is.Not.Null));

        await cut.InvokeAsync(() => cut.Find("#btn-encrypted-restore-take-id").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(restoredFile, Is.EqualTo("hnmo-backup-20261227-060000.zip"));
            Assert.That(restoredInstallId, Is.EqualTo("takeBackup"));
            Assert.That(callbackCount, Is.EqualTo(1));
            Assert.That(cut.Find("#encrypted-restore-success"), Is.Not.Null);
        });
        Assert.That(cut.Markup, Does.Not.Contain("never-leak-restore-token"));
    }

    [TestCase("en")]
    [TestCase("vi")]
    public async Task LowDiskAndOver256MbUpload_CheckDiskFirstAndAllowStreamingPast256MbAsync(string cultureName)
    {
        SetCulture(cultureName);
        EncryptedBackupRestoreCard.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        EncryptedBackupRestoreCard.HostTokenForTests = () => "never-leak-restore-token";

        const long sizeOver256Mb = 270L * 1024L * 1024L;
        var prevDiskHook = EncryptedBackupRestoreCard.FreeDiskBytesForTests;
        var postedCount = 0;
        var streamDisposedOrOpened = false;
        using var client = new HttpClient(new StubHandler(req =>
        {
            postedCount++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {
                      "ok": true,
                      "fileName": "hnmo-backup-20261227-072000.zip",
                      "databases": ["hnmo"],
                      "hasDatabaseDump": true,
                      "fromOtherFolder": false,
                      "isLegacyUnverified": false
                    }
                    """, Encoding.UTF8, "application/json"),
            };
        }));

        try
        {
            using var bunit = new BunitContext();
            bunit.JSInterop.Mode = JSRuntimeMode.Loose;
            bunit.Services.AddLogging();
            bunit.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var cut = bunit.Render<EncryptedBackupRestoreCard>(p => p.Add(c => c.Client, client));
            var inputFile = cut.FindComponent<InputFile>();
            var largeBrowserFile = new LargeStubBrowserFile("large-backup.enc", sizeOver256Mb, () => streamDisposedOrOpened = true);
            await cut.InvokeAsync(() => inputFile.Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs([largeBrowserFile])));

            // 1. Insufficient disk space is refused cleanly before any upload starts.
            EncryptedBackupRestoreCard.FreeDiskBytesForTests = () => 100L * 1024L * 1024L;
            cut.Find("#encrypted-restore-key").Change("ABCD-2345-EFGH-6789-JKLM-NPQR-STVW-XYZ2");
            await cut.InvokeAsync(() => cut.Find("#btn-restore-encrypted-submit").Click());
            Assert.That(postedCount, Is.EqualTo(0));
            Assert.That(
                cut.Find("#encrypted-restore-error").TextContent,
                Does.Contain(cultureName == "vi" ? "dung lượng trống" : "free disk space"));

            // 2. Sufficient disk space allows >256 MB OpenReadStream(long.MaxValue) to stream cleanly.
            EncryptedBackupRestoreCard.FreeDiskBytesForTests = () => 5L * 1024L * 1024L * 1024L;
            await cut.InvokeAsync(() => cut.Find("#btn-restore-encrypted-submit").Click());
            Assert.Multiple(() =>
            {
                Assert.That(streamDisposedOrOpened, Is.True);
                Assert.That(postedCount, Is.GreaterThanOrEqualTo(1));
            });
        }
        finally
        {
            EncryptedBackupRestoreCard.FreeDiskBytesForTests = prevDiskHook;
        }
    }

    /// <summary>
    /// Linux T7: <see cref="EncryptedBackupRestoreCard.TryGetHostFreeDiskBytes"/> queries the resolved save directory
    /// (or nearest existing ancestor on a fresh install) rather than <c>Path.GetPathRoot</c> (<c>/</c> on Linux).
    /// </summary>
    [Test]
    [NonParallelizable]
    public void TryGetHostFreeDiskBytes_QueriesSettingsDirectoryOrNearestAncestorInsteadOfRoot()
    {
        var prevSettingsEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-enc-disk-" + Guid.NewGuid().ToString("N"));
        var appRoot = Path.Combine(tempRoot, "app");
        var serverDir = Path.Combine(appRoot, "server");
        var saveDir = Path.Combine(appRoot, "save");
        Directory.CreateDirectory(appRoot);

        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, null);
            var probed = new List<string>();

            // 1. Neither server/ nor ../save exists yet -> ResolveDefaultPath returns <app>/server/save/hnmo-settings.json -> climbs to existing <app>.
            var okMissingAll = EncryptedBackupRestoreCard.TryGetHostFreeDiskBytes(
                out var missingAllFree,
                serverDir,
                queryDir =>
                {
                    probed.Add(queryDir);
                    return (true, 200_000_000_000L, 45_000_000_000L);
                });

            // 2. server/ exists without ../save -> ResolveDefaultPath returns <app>/server/save/hnmo-settings.json -> climbs to existing <server>.
            Directory.CreateDirectory(serverDir);
            var okMissingSave = EncryptedBackupRestoreCard.TryGetHostFreeDiskBytes(
                out var missingSaveFree,
                serverDir,
                queryDir =>
                {
                    probed.Add(queryDir);
                    return (true, 200_000_000_000L, 40_000_000_000L);
                });

            // 3. ../save exists -> ResolveDefaultPath returns <app>/save/hnmo-settings.json -> probes <save> directly.
            Directory.CreateDirectory(saveDir);
            var okExistingSave = EncryptedBackupRestoreCard.TryGetHostFreeDiskBytes(
                out var existingSaveFree,
                serverDir,
                queryDir =>
                {
                    probed.Add(queryDir);
                    return (true, 200_000_000_000L, 35_000_000_000L);
                });

            var okLive = EncryptedBackupRestoreCard.TryGetHostFreeDiskBytes(out var liveFree, serverDir);

            Assert.Multiple(() =>
            {
                Assert.That(okMissingAll, Is.True);
                Assert.That(missingAllFree, Is.EqualTo(45_000_000_000L));
                Assert.That(okMissingSave, Is.True);
                Assert.That(missingSaveFree, Is.EqualTo(40_000_000_000L));
                Assert.That(okExistingSave, Is.True);
                Assert.That(existingSaveFree, Is.EqualTo(35_000_000_000L));
                Assert.That(okLive, Is.True);
                Assert.That(liveFree, Is.GreaterThan(0L));
                Assert.That(probed, Has.Count.EqualTo(3));
                Assert.That(probed[0], Is.Not.EqualTo(Path.GetPathRoot(saveDir)));
                Assert.That(Path.GetFileName(probed[0]), Is.EqualTo("app"));
                Assert.That(probed[1], Is.Not.EqualTo(Path.GetPathRoot(saveDir)));
                Assert.That(Path.GetFileName(probed[1]), Is.EqualTo("server"));
                Assert.That(probed[2], Is.Not.EqualTo(Path.GetPathRoot(saveDir)));
                Assert.That(Path.GetFileName(probed[2]), Is.EqualTo("save"));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, prevSettingsEnv);
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class LargeStubBrowserFile(string name, long size, Action onOpened) : IBrowserFile
    {
        public string Name => name;

        public DateTimeOffset LastModified => DateTimeOffset.UtcNow;

        public long Size => size;

        public string ContentType => "application/octet-stream";

        public System.IO.Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
        {
            if (this.Size > maxAllowedSize)
            {
                throw new IOException($"Supplied file with size {this.Size} bytes exceeds the maximum of {maxAllowedSize} bytes.");
            }

            onOpened();
            return new MemoryStream(Encoding.UTF8.GetBytes("stream-head"));
        }
    }

    private static void SetCulture(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
