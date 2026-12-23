// <copyright file="DbLogRetentionPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Microsoft.AspNetCore.Http;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// bUnit tests for <see cref="DbLogRetention"/> (<c>/db-log-retention</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DbLogRetentionPageTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private BunitContext _context = null!;
    private CultureInfo _prevCulture = null!;
    private string _saveDir = null!;

    /// <summary>Sets up bUnit context and isolated save folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._saveDir = Path.Combine(Path.GetTempPath(), $"hnmo-dbr-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._saveDir);
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        var auth = this._context.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Disposes bUnit context and temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._prevCulture;
        if (Directory.Exists(this._saveDir))
        {
            Directory.Delete(this._saveDir, recursive: true);
        }
    }

    /// <summary>Edits and persists retention settings locally when Bridge is unavailable.</summary>
    [Test]
    public void SavesRetentionSettingsAndTogglesHelp()
    {
        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        cut.Find("#dbr-db-days").Change("45");
        cut.Find("#dbr-log-days").Change("21");
        cut.Find("#dbr-log-mb").Change("500");
        cut.Find("#dbr-save").Click();

        var loaded = MaintenanceSettings.Load(this._saveDir);
        Assert.That(loaded.DbLogRetentionDays, Is.EqualTo(45));
        Assert.That(loaded.MaxLogDays, Is.EqualTo(21));
        Assert.That(loaded.MaxLogTotalMb, Is.EqualTo(500));
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain("next maintenance cycle"));
        Assert.That(cut.FindAll("details.page-help"), Has.Count.EqualTo(1));
    }

    /// <summary>Loads and saves all 8 new maintenance fields via Bridge IPC while preserving CrashWatch fields and clamping bounds.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task LoadsAndSavesAllFieldsViaBridgePreservingCrashWatchAndClampingAsync()
    {
        var bridgeSettings = new MaintenanceSettings
        {
            DbLogRetentionDays = 60,
            MaxLogDays = 10,
            MaxLogTotalMb = 300,
            MaxLogFileMb = 12,
            AutoBackupEnabled = false,
            AutoBackupHourSydney = 3,
            BackupKeepDaily = 5,
            BackupKeepWeekly = 2,
            BackupKeepMonthly = 1,
            VacuumIntervalHours = 48,
            LowDiskWarningMb = 4096,
            AutoRestartOnCrash = false,
            MaxCrashRestartsPerHour = 17,
            CrashRestartDelaySeconds = 9,
        };
        var calls = new ConcurrentQueue<(HttpMethod Method, string Path, string? Token)>();
        MaintenanceSettings? posted = null;
        var getCount = 0;

        using var http = new HttpClient(new StubHandler(async req =>
        {
            var token = req.Headers.TryGetValues(HostSetupEndpoints.TokenHeaderName, out var vals) ? vals.SingleOrDefault() : null;
            calls.Enqueue((req.Method, req.RequestUri!.AbsolutePath, token));

            if (req.RequestUri.AbsolutePath == "/api/control/maintenance-settings" && req.Method == HttpMethod.Get)
            {
                getCount++;
                if (getCount == 2)
                {
                    // Simulate CrashWatch updating restart fields while the page is open.
                    bridgeSettings.AutoRestartOnCrash = false;
                    bridgeSettings.MaxCrashRestartsPerHour = 23;
                    bridgeSettings.CrashRestartDelaySeconds = 19;
                }

                return JsonResponse(HttpStatusCode.OK, bridgeSettings);
            }

            if (req.RequestUri.AbsolutePath == "/api/control/maintenance-settings" && req.Method == HttpMethod.Post)
            {
                var body = await req.Content!.ReadAsStringAsync().ConfigureAwait(false);
                posted = JsonSerializer.Deserialize<MaintenanceSettings>(body, WebJson)!;
                posted.Clamp();
                bridgeSettings = posted;
                return JsonResponse(HttpStatusCode.OK, posted);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "test-maint-token"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("#dbr-log-file-mb").GetAttribute("value"), Is.EqualTo("12"));
            Assert.That(cut.Find("#dbr-low-disk-mb").GetAttribute("value"), Is.EqualTo("4096"));
        });

        cut.Find("#dbr-log-file-mb").Change("9999");
        cut.Find("#dbr-auto-backup-enabled").Change(true);
        cut.Find("#dbr-auto-backup-hour").Change("99");
        cut.Find("#dbr-backup-daily").Change("0");
        cut.Find("#dbr-backup-weekly").Change("200");
        cut.Find("#dbr-backup-monthly").Change("-3");
        cut.Find("#dbr-vacuum-hours").Change("900");
        cut.Find("#dbr-low-disk-mb").Change("10");

        await cut.InvokeAsync(() => cut.Find("#dbr-save").Click());

        Assert.That(posted, Is.Not.Null);
        Assert.That(posted!.MaxLogFileMb, Is.EqualTo(1024));
        Assert.That(posted.AutoBackupEnabled, Is.True);
        Assert.That(posted.AutoBackupHourSydney, Is.EqualTo(23));
        Assert.That(posted.BackupKeepDaily, Is.EqualTo(1));
        Assert.That(posted.BackupKeepWeekly, Is.EqualTo(104));
        Assert.That(posted.BackupKeepMonthly, Is.EqualTo(0));
        Assert.That(posted.VacuumIntervalHours, Is.EqualTo(720));
        Assert.That(posted.LowDiskWarningMb, Is.EqualTo(64));
        Assert.That(posted.AutoRestartOnCrash, Is.False);
        Assert.That(posted.MaxCrashRestartsPerHour, Is.EqualTo(23));
        Assert.That(posted.CrashRestartDelaySeconds, Is.EqualTo(19));
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain("executed immediately"));
        Assert.That(calls.Select(c => c.Token), Has.All.EqualTo("test-maint-token"));
        Assert.That(calls.Any(c => c.Method == HttpMethod.Get && c.Path == "/api/control/maintenance-settings"), Is.True);
        Assert.That(calls.Any(c => c.Method == HttpMethod.Post && c.Path == "/api/control/maintenance-settings"), Is.True);
    }

    /// <summary>Runs Bridge offline fallback saving settings, preserving CrashWatch fields, and applying backup retention.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task OfflineFallbackSavesLocallyPreservesCrashWatchAndAppliesRetentionAsync()
    {
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = false,
            MaxCrashRestartsPerHour = 11,
            CrashRestartDelaySeconds = 14,
            BackupKeepDaily = 1,
            BackupKeepWeekly = 0,
            BackupKeepMonthly = 0,
        });
        var backupsDir = Path.Combine(this._saveDir, "backups");
        Directory.CreateDirectory(backupsDir);
        var older = Path.Combine(backupsDir, "hnmo-backup-20261201-040000.zip");
        var newer = Path.Combine(backupsDir, "hnmo-backup-20261202-040000.zip");
        WriteAutomaticBackup(older);
        WriteAutomaticBackup(newer);
        File.SetLastWriteTimeUtc(older, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(newer, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));

        using var http = new HttpClient(new StubHandler((Func<HttpRequestMessage, HttpResponseMessage>)(_ => throw new HttpRequestException("offline"))));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "offline-token"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        cut.Find("#dbr-backup-daily").Change("1");
        cut.Find("#dbr-backup-weekly").Change("0");
        cut.Find("#dbr-backup-monthly").Change("0");
        cut.Find("#dbr-log-file-mb").Change("25");
        await cut.InvokeAsync(() => cut.Find("#dbr-save").Click());

        var loaded = MaintenanceSettings.Load(this._saveDir);
        Assert.That(loaded.MaxLogFileMb, Is.EqualTo(25));
        Assert.That(loaded.AutoRestartOnCrash, Is.False);
        Assert.That(loaded.MaxCrashRestartsPerHour, Is.EqualTo(11));
        Assert.That(loaded.CrashRestartDelaySeconds, Is.EqualTo(14));
        Assert.That(File.Exists(newer), Is.True);
        Assert.That(File.Exists(older), Is.False);
        Assert.That(cut.Find("#dbr-bridge-offline-note").TextContent, Does.Contain("next maintenance cycle"));
    }

    private static void WriteAutomaticBackup(string path)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry("backup-contents.json").Open());
        writer.Write("{\"Format\":1,\"Databases\":[],\"Manual\":false}");
    }

    /// <summary>Executes PostgreSQL VACUUM via Bridge IPC and handles success, unavailability, and refusal without leaking tokens.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task VacuumHandlesSuccessRefusalAndUnavailableAsync()
    {
        var mode = "ok";
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings")
            {
                return JsonResponse(HttpStatusCode.OK, new MaintenanceSettings());
            }

            if (req.RequestUri.AbsolutePath == "/api/control/vacuum" && req.Method == HttpMethod.Post)
            {
                Assert.That(req.Headers.GetValues(HostSetupEndpoints.TokenHeaderName).Single(), Is.EqualTo("secret-vacuum-token"));
                return mode switch
                {
                    "ok" => JsonResponse(HttpStatusCode.OK, new
                    {
                        vacuumRan = true,
                        lastAutoBackupSydney = "2026-12-21 04:00:00",
                        lastVacuumSydney = "2026-12-21 12:05:00",
                    }),
                    "skip" => JsonResponse(HttpStatusCode.OK, new
                    {
                        vacuumRan = false,
                        lastAutoBackupSydney = "2026-12-21 04:00:00",
                        lastVacuumSydney = (string?)null,
                    }),
                    "refuse" => JsonResponse(HttpStatusCode.BadRequest, new
                    {
                        message = "Maintenance unavailable secret-vacuum-token",
                        messageKey = "maintenanceUnavailable",
                    }),
                    _ => throw new HttpRequestException("down"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "secret-vacuum-token"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        await cut.InvokeAsync(() => cut.Find("#dbr-vacuum").Click());
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain("completed"));
        Assert.That(cut.Find("#dbr-last-backup").TextContent, Is.EqualTo("2026-12-21 04:00:00"));
        Assert.That(cut.Find("#dbr-last-vacuum").TextContent, Is.EqualTo("2026-12-21 12:05:00"));

        mode = "skip";
        await cut.InvokeAsync(() => cut.Find("#dbr-vacuum").Click());
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain("skipped"));

        mode = "refuse";
        await cut.InvokeAsync(() => cut.Find("#dbr-vacuum").Click());
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain("refused").And.Not.Contain("secret-vacuum-token"));

        mode = "down";
        await cut.InvokeAsync(() => cut.Find("#dbr-vacuum").Click());
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain("unreachable"));
    }

    /// <summary>Verifies non-Administrator callers see unauthorized alert and cannot load, save, or run VACUUM.</summary>
    [Test]
    public void NonAdministratorCannotSaveOrRunVacuum()
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler(_ =>
        {
            calls++;
            return JsonResponse(HttpStatusCode.OK, new MaintenanceSettings());
        }));
        using var nonAdminContext = new BunitContext();
        nonAdminContext.JSInterop.Mode = JSRuntimeMode.Loose;
        nonAdminContext.Services.AddSingleton(Mock.Of<IToastService>());
        nonAdminContext.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));
        var auth = nonAdminContext.AddAuthorization();
        auth.SetAuthorized("viewer");
        auth.SetRoles(AdminRoles.Viewer);
        nonAdminContext.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = nonAdminContext.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        Assert.That(cut.FindAll("#dbr-unauthorized"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#dbr-settings"), Is.Empty);
        Assert.That(cut.FindAll("#dbr-archives"), Is.Empty);
        Assert.That(cut.FindAll("#dbr-vacuum"), Is.Empty);
        Assert.That(calls, Is.EqualTo(0));
    }

    /// <summary>Skips POST /api/control/maintenance-settings when pre-save GET already proved Bridge unreachable.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task SaveSkipsPostWhenGetReportsBridgeUnreachableAsync()
    {
        var postCalls = 0;
        using var http = new HttpClient(new StubHandler((Func<HttpRequestMessage, HttpResponseMessage>)(req =>
        {
            if (req.Method == HttpMethod.Post)
            {
                postCalls++;
            }

            throw new HttpRequestException("offline");
        })));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        cut.Find("#dbr-log-file-mb").Change("18");
        await cut.InvokeAsync(() => cut.Find("#dbr-save").Click());

        Assert.That(postCalls, Is.EqualTo(0));
        Assert.That(MaintenanceSettings.Load(this._saveDir).MaxLogFileMb, Is.EqualTo(18));
    }

    /// <summary>Skips POST and local fallback when pre-save GET returns a reachable non-OK response.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="kind">Failure mode returned by the second GET.</param>
    /// <param name="expectedText">Expected localized error substring.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en", "500", "Could not save settings via the launcher")]
    [TestCase("vi", "401", "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ")]
    [TestCase("en", "malformed", "unreadable response")]
    [TestCase("en", "tooLarge", "maximum allowed size")]
    public async Task SaveSkipsPostAndLocalFallbackWhenGetIsReachableNonOkAsync(string culture, string kind, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings
        {
            MaxLogFileMb = 10,
            AutoRestartOnCrash = false,
            MaxCrashRestartsPerHour = 7,
            CrashRestartDelaySeconds = 12,
        });

        var getCalls = 0;
        var postCalls = 0;
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.Method == HttpMethod.Post)
            {
                postCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings")
            {
                getCalls++;
                if (getCalls == 1)
                {
                    return JsonResponse(HttpStatusCode.OK, new MaintenanceSettings { MaxLogFileMb = 10 });
                }

                return kind switch
                {
                    "500" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                    "401" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                    "malformed" => new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{bad-json", Encoding.UTF8, "application/json"),
                    },
                    _ => new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(new string('x', (512 * 1024) + 32), Encoding.UTF8, "application/json"),
                    },
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        cut.Find("#dbr-log-file-mb").Change("42");
        await cut.InvokeAsync(() => cut.Find("#dbr-save").Click());

        Assert.That(postCalls, Is.EqualTo(0));
        Assert.That(MaintenanceSettings.Load(this._saveDir).MaxLogFileMb, Is.EqualTo(10));
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain(expectedText));
    }

    /// <summary>Does not race local save or backup rotation when POST is interrupted after a successful pre-save GET.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task SaveDoesNotRaceLocalFallbackAfterPostIoFailureAsync()
    {
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings { MaxLogFileMb = 10 });
        using var http = new HttpClient(new StubHandler((Func<HttpRequestMessage, HttpResponseMessage>)(req =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings")
            {
                return JsonResponse(HttpStatusCode.OK, new MaintenanceSettings { MaxLogFileMb = 10 });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings")
            {
                throw new IOException("connection reset");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        })));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        cut.Find("#dbr-log-file-mb").Change("33");
        await cut.InvokeAsync(() => cut.Find("#dbr-save").Click());

        Assert.That(MaintenanceSettings.Load(this._saveDir).MaxLogFileMb, Is.EqualTo(10));
        Assert.That(cut.Find("#dbr-msg").TextContent, Does.Contain("interrupted while saving"));
    }

    /// <summary>Populates last auto-backup and last VACUUM timestamps on initial load from GET /api/control/status.</summary>
    [Test]
    public void LoadsInitialBackupAndVacuumTimestampsFromStatus()
    {
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings")
            {
                return JsonResponse(HttpStatusCode.OK, new MaintenanceSettings());
            }

            if (req.RequestUri.AbsolutePath == "/api/control/status")
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    lastAutoBackupSydney = "2026-12-20 04:00:00",
                    lastVacuumSydney = "2026-12-20 06:30:00",
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("#dbr-last-backup").TextContent, Is.EqualTo("2026-12-20 04:00:00"));
            Assert.That(cut.Find("#dbr-last-vacuum").TextContent, Is.EqualTo("2026-12-20 06:30:00"));
        });
    }

    /// <summary>Shows a generic localized error message and logs exception details server-side when export fails.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedText">Expected localized failure message.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en", "Database log export failed. Check the server logs for details.")]
    [TestCase("vi", "Xuất nhật ký CSDL thất bại. Kiểm tra nhật ký máy chủ để biết chi tiết.")]
    public async Task ExportAndPurgeHidesRawExceptionMessageAndLogsErrorAsync(string culture, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        const string sensitiveDetail = "NpgsqlException SQL syntax detail leaked-secret-fragment";
        var toastMock = new Mock<IToastService>();
        var loggerMock = new Mock<ILogger<DbLogRetention>>();
        var exporterMock = new Mock<IDbLogRetentionExporter>();
        exporterMock
            .Setup(e => e.ExportAndPurgeOlderThan(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Throws(new InvalidOperationException(sensitiveDetail));

        using var localContext = new BunitContext();
        localContext.JSInterop.Mode = JSRuntimeMode.Loose;
        localContext.Services.AddSingleton(toastMock.Object);
        localContext.Services.AddSingleton(loggerMock.Object);
        var auth = localContext.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        localContext.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var prevExporter = DbLogRetentionRegistry.Current;
        DbLogRetentionRegistry.Current = exporterMock.Object;
        try
        {
            var cut = localContext.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
            await cut.InvokeAsync(() => cut.Find("#dbr-purge").Click());

            var msg = cut.Find("#dbr-msg").TextContent;
            Assert.That(msg, Is.EqualTo(expectedText));
            Assert.That(msg, Does.Not.Contain("SQL").And.Not.Contain("leaked-secret-fragment"));
            toastMock.Verify(t => t.ShowError(expectedText, null), Times.Once);
            loggerMock.Verify(
                l => l.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    It.Is<Exception>(ex => ex.Message.Contains(sensitiveDetail, StringComparison.Ordinal)),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }
        finally
        {
            DbLogRetentionRegistry.Current = prevExporter;
        }
    }

    /// <summary>Shows tray-icon guidance on 401/403 and plain guidance without raw HTTP codes on 500.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="status">HTTP status code.</param>
    /// <param name="expectedText">Expected localized message substring.</param>
    [TestCase("en", HttpStatusCode.Unauthorized, "Open HNMO from the HNMO icon next to the clock → Open admin panel.")]
    [TestCase("vi", HttpStatusCode.Forbidden, "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.")]
    [TestCase("en", HttpStatusCode.InternalServerError, "Check that the database and launcher are running and try again.")]
    [TestCase("vi", HttpStatusCode.InternalServerError, "Hãy kiểm tra cơ sở dữ liệu và trình khởi chạy đang chạy rồi thử lại.")]
    public async Task FormatsVacuumHttpErrorsWithoutRawCodesAsync(string culture, HttpStatusCode status, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var http = new HttpClient(new StubHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings"
                ? JsonResponse(HttpStatusCode.OK, new MaintenanceSettings())
                : new HttpResponseMessage(status)));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        await cut.InvokeAsync(() => cut.Find("#dbr-vacuum").Click());

        var msg = cut.Find("#dbr-msg").TextContent;
        Assert.That(msg, Does.Contain(expectedText));
        Assert.That(msg, Does.Not.Contain("HTTP 401").And.Not.Contain("HTTP 403").And.Not.Contain("HTTP 500"));
    }

    /// <summary>Maps Bridge <c>messageKey</c> values to localized EN/VI text without mixing English error text into Vietnamese.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="messageKey">Bridge message key.</param>
    /// <param name="expectedText">Expected localized message.</param>
    [TestCase("en", "maintenanceUnavailable", "VACUUM refused: Maintenance service is unavailable.")]
    [TestCase("vi", "maintenanceUnavailable", "Yêu cầu VACUUM bị từ chối: Dịch vụ bảo trì hiện không khả dụng.")]
    [TestCase("en", "launcherDisabled", "Launcher control is disabled on this server.")]
    [TestCase("vi", "launcherDisabled", "Trình điều khiển khởi chạy đang bị tắt trên máy chủ này.")]
    [TestCase("en", "serviceFailed", "Launcher service failed to process the request. Check the launcher logs and try again.")]
    [TestCase("vi", "serviceFailed", "Dịch vụ trình khởi chạy xử lý yêu cầu thất bại. Hãy kiểm tra nhật ký trình khởi chạy và thử lại.")]
    [TestCase("en", "timeout", "The launcher request timed out. Check the launcher status and try again.")]
    [TestCase("vi", "timeout", "Yêu cầu tới trình khởi chạy đã quá thời gian chờ. Hãy kiểm tra trạng thái trình khởi chạy và thử lại.")]
    [TestCase("en", "responseTooLarge", "Launcher response exceeded the maximum allowed size.")]
    [TestCase("vi", "responseTooLarge", "Phản hồi từ trình khởi chạy vượt quá dung lượng cho phép.")]
    [TestCase("en", "invalidResponse", "Launcher answered with an unreadable response.")]
    [TestCase("vi", "invalidResponse", "Trình khởi chạy trả về dữ liệu không hợp lệ.")]
    public async Task MapsBridgeMessageKeysToLocalizedTextAsync(string culture, string messageKey, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        const string rawEnglish = "Raw English bridge diagnostic";
        using var http = new HttpClient(new StubHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings"
                ? JsonResponse(HttpStatusCode.OK, new MaintenanceSettings())
                : JsonResponse(HttpStatusCode.BadRequest, new { message = rawEnglish, messageKey })));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        await cut.InvokeAsync(() => cut.Find("#dbr-vacuum").Click());

        var msg = cut.Find("#dbr-msg").TextContent;
        Assert.That(msg, Is.EqualTo(expectedText));
        Assert.That(msg, Does.Not.Contain(rawEnglish));
    }

    /// <summary>Falls back to generic localized text when Bridge <c>messageKey</c> is unknown and no raw error is provided.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedText">Expected fallback text.</param>
    [TestCase("en", "Could not run PostgreSQL VACUUM ANALYZE. Check that the database and launcher are running and try again.")]
    [TestCase("vi", "Không thể chạy PostgreSQL VACUUM ANALYZE. Hãy kiểm tra cơ sở dữ liệu và trình khởi chạy đang chạy rồi thử lại.")]
    public async Task UnknownMessageKeyFallsBackToLocalizedTextAsync(string culture, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var http = new HttpClient(new StubHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/control/maintenance-settings"
                ? JsonResponse(HttpStatusCode.OK, new MaintenanceSettings())
                : JsonResponse(HttpStatusCode.BadRequest, new { messageKey = "unmappedFutureKey" })));
        this._context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok"));

        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        await cut.InvokeAsync(() => cut.Find("#dbr-vacuum").Click());

        Assert.That(cut.Find("#dbr-msg").TextContent, Is.EqualTo(expectedText));
    }

    /// <summary>Verifies English and Vietnamese labels render properly.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedHeading">Expected heading text.</param>
    [TestCase("en", "Database log retention & export")]
    [TestCase("vi", "Lưu trữ & Xuất nhật ký CSDL")]
    public void RendersEnglishAndVietnamese(string culture, string expectedHeading)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var cut = this._context.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, this._saveDir));
        Assert.That(cut.Find("h1").TextContent, Does.Contain(expectedHeading));
    }

    /// <summary>i326: remote admins see scrubbed error text without full paths; host computer sees raw detail only inside <c>&lt;details&gt;</c>.</summary>
    /// <param name="isHost">Whether the request originates from the host computer.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void SaveErrorScrubsSaveDirectoryAndPlacesRawDetailInDetailsOnHost(bool isHost)
    {
        var blockedPath = Path.Combine(this._saveDir, "blocked-save");
        File.WriteAllText(blockedPath, "not-a-directory");
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        http.Request.Host = new HostString("localhost", 8095);
        if (!isHost)
        {
            http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
        }

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        var auth = ctx.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = ctx.Render<DbLogRetention>(p => p.Add(x => x.SaveDirectory, blockedPath));
        cut.Find("#dbr-save").Click();
        cut.WaitForState(() => cut.FindAll("#dbr-msg").Count > 0);
        var msg = cut.Find("#dbr-msg");

        if (isHost)
        {
            var details = cut.Find("#dbr-msg-details");
            var withoutDetails = msg.TextContent.Replace(details.TextContent, string.Empty, StringComparison.Ordinal);
            Assert.Multiple(() =>
            {
                Assert.That(withoutDetails, Does.Not.Contain(this._saveDir));
                Assert.That(details.QuerySelector("code")!.TextContent, Does.Contain(this._saveDir));
            });
        }
        else
        {
            Assert.Multiple(() =>
            {
                Assert.That(msg.TextContent, Does.Not.Contain(this._saveDir));
                Assert.That(cut.FindAll("#dbr-msg-details"), Is.Empty);
            });
        }
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload, WebJson), Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> syncRespond)
            : this(req => Task.FromResult(syncRespond(req)))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request);
    }
}
