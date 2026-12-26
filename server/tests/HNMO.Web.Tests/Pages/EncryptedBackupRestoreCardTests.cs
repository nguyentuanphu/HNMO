// <copyright file="EncryptedBackupRestoreCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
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
