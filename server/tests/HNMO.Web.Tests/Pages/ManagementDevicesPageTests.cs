// <copyright file="ManagementDevicesPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Regression tests for <see cref="ManagementDevices"/> (i262 Batch 2 A3): EN/VI localization,
/// fail-closed non-admin access, local inline SVG QR pairing, device listing, revocation confirmation,
/// and never exposing the loopback host token to the browser or logs.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ManagementDevicesPageTests
{
    private CultureInfo _previousCulture = null!;
    private string? _previousPort;
    private string? _previousToken;
    private Func<string?>? _previousUrlHook;
    private Func<string?>? _previousTokenHook;

    /// <summary>Saves process-wide env vars and static test hooks.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
        this._previousPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        this._previousUrlHook = ManagementDevices.LauncherUrlForTests;
        this._previousTokenHook = ManagementDevices.HostTokenForTests;
    }

    /// <summary>Restores culture, env vars, and static test hooks.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._previousPort);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
        ManagementDevices.LauncherUrlForTests = this._previousUrlHook;
        ManagementDevices.HostTokenForTests = this._previousTokenHook;
    }

    /// <summary>Verifies non-Administrator users fail closed with zero bridge HTTP calls.</summary>
    /// <param name="role">Non-admin role.</param>
    [TestCase("Viewer")]
    [TestCase("Operator")]
    public void NonAdministratorFailsClosedWithoutCallingBridge(string role)
    {
        ManagementDevices.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ManagementDevices.HostTokenForTests = () => "secret-mgmt-token";

        var calls = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            calls++;
            return OkJson("{\"devices\":[]}");
        }));

        using var context = new BunitContext();
        context.Services.AddLogging();
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.AddAuthorization().SetAuthorized("user").SetRoles(role);

        var cut = context.Render<ManagementDevices>(p => p.Add(c => c.Client, client));

        Assert.That(cut.Find("#management-devices-forbidden").TextContent, Does.Contain("Administrator"));
        Assert.That(calls, Is.EqualTo(0));
        Assert.That(cut.Markup, Does.Not.Contain("secret-mgmt-token"));
    }

    /// <summary>Verifies missing launcher port logs a warning without leaking the host token and shows localized guidance.</summary>
    /// <param name="cultureName">UI culture.</param>
    /// <param name="expectedHeading">Expected localized heading.</param>
    [TestCase("en", "Launcher controls unavailable")]
    [TestCase("vi", "Không thể kết nối trình khởi chạy")]
    public void LauncherPortUnsetShowsLocalizedUnavailableCardWithoutTokenLeak(string cultureName, string expectedHeading)
    {
        SetCulture(cultureName);
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "super-secret-device-token");
        ManagementDevices.LauncherUrlForTests = null;
        ManagementDevices.HostTokenForTests = null;

        var logs = new RecordingLoggerProvider();
        using var context = new BunitContext();
        context.Services.AddLogging(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Warning));
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ManagementDevices>();

        var card = cut.Find("#management-devices-launcher-unavailable");
        Assert.That(card.TextContent, Does.Contain(expectedHeading));
        Assert.That(card.TextContent, Does.Not.Contain(HostSettingsStore.LauncherWebPortVariableName), "No technical names for the host");
        Assert.That(cut.Markup, Does.Not.Contain("super-secret-device-token"));
        Assert.That(logs.Messages.Select(m => m.Message), Has.None.Contains("super-secret-device-token"));
    }

    /// <summary>Verifies pairing flow renders code, expiry, local inline SVG QR (no external URL), device listing, and revoke confirmation.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <returns>Async test task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task StartPairingListAndRevokeFlowWorkInEnglishAndVietnameseAsync(string cultureName)
    {
        SetCulture(cultureName);
        ManagementDevices.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ManagementDevices.HostTokenForTests = () => "never-leak-this-token";

        var created = new DateTimeOffset(2026, 12, 20, 1, 2, 3, TimeSpan.Zero);
        var lastUsed = new DateTimeOffset(2026, 12, 20, 2, 3, 4, TimeSpan.Zero);
        var revoked = false;
        var requests = new ConcurrentQueue<(HttpMethod Method, string Path, string? Token, string? Body)>();

        using var client = new HttpClient(new StubHandler(req =>
        {
            var token = req.Headers.TryGetValues(HostSetupEndpoints.TokenHeaderName, out var vals) ? vals.SingleOrDefault() : null;
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            var path = req.RequestUri!.AbsolutePath;
            requests.Enqueue((req.Method, path, token, body));

            if (path == "/api/control/devices" && req.Method == HttpMethod.Get)
            {
                var payload = new
                {
                    devices = new object[]
                    {
                        new
                        {
                            deviceId = "dev-alpha",
                            name = "OwnerPhone",
                            role = "Operator",
                            createdUtc = created,
                            lastUsedUtc = lastUsed,
                            revokedUtc = revoked ? created.AddHours(3) : (DateTimeOffset?)null,
                            pairedBy = "",
                        },
                        new
                        {
                            deviceId = "dev-beta",
                            name = "AuditBox",
                            role = "Viewer",
                            createdUtc = created,
                            lastUsedUtc = (DateTimeOffset?)null,
                            revokedUtc = (DateTimeOffset?)null,
                            pairedBy = "AdminLaptop",
                        },
                    },
                };
                return OkJson(JsonSerializer.Serialize(payload));
            }

            if (path == "/api/control/pairing/start" && req.Method == HttpMethod.Post)
            {
                return OkJson(JsonSerializer.Serialize(new
                {
                    code = "ABCD-2345",
                    role = "Operator",
                    expiresUtc = created.AddMinutes(5),
                }));
            }

            if (path == "/api/control/devices/dev-alpha/revoke" && req.Method == HttpMethod.Post)
            {
                revoked = true;
                return OkJson("{\"revoked\":true,\"deviceId\":\"dev-alpha\"}");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = new BunitContext();
        context.Services.AddLogging();
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ManagementDevices>(p => p.Add(c => c.Client, client));

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#management-devices-table tbody tr"), Has.Count.EqualTo(2));
        });

        Assert.That(cut.Markup, Does.Not.Contain("never-leak-this-token"));
        Assert.That(cut.Find("#management-devices-table").TextContent, Does.Contain("OwnerPhone").And.Contain("AuditBox"));
        Assert.That(cut.Find("#management-devices-table").TextContent, Does.Contain(cultureName == "vi" ? "Người ghép nối" : "Paired by").And.Contain(cultureName == "vi" ? "Máy này" : "This computer").And.Contain("AdminLaptop"));

        // Select Operator and generate pairing code + local SVG QR.
        await cut.InvokeAsync(() => cut.Find("#pairing-role").Change("Operator"));
        await cut.InvokeAsync(() => cut.Find("#btn-start-pairing").Click());

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("#pairing-code").TextContent.Trim(), Is.EqualTo("ABCD-2345"));
            Assert.That(cut.Find("#pairing-expires").TextContent, Does.Contain("2026-12-20 01:07:03"));
            var qr = cut.Find("#pairing-qr");
            Assert.That(qr.QuerySelector("svg"), Is.Not.Null);
            Assert.That(qr.QuerySelectorAll("script, image"), Is.Empty);
            Assert.That(qr.InnerHtml, Does.Not.Contain("src=\"http").And.Not.Contain("href=\"http").And.Not.Contain("url(http").And.Not.Contain("https://"));
        });

        // Revoke requires explicit confirmation; Cancel sends no revoke request.
        await cut.InvokeAsync(() => cut.Find("#btn-revoke-dev-alpha").Click());
        Assert.That(cut.Find("#management-devices-revoke-confirm").TextContent, Does.Contain("OwnerPhone"));
        Assert.That(requests.Any(r => r.Path.EndsWith("/revoke", StringComparison.Ordinal)), Is.False);

        await cut.InvokeAsync(() => cut.Find("#btn-revoke-cancel").Click());
        Assert.That(cut.FindAll("#management-devices-revoke-confirm"), Is.Empty);
        Assert.That(requests.Any(r => r.Path.EndsWith("/revoke", StringComparison.Ordinal)), Is.False);

        await cut.InvokeAsync(() => cut.Find("#btn-revoke-dev-alpha").Click());
        await cut.InvokeAsync(() => cut.Find("#btn-revoke-confirm").Click());

        cut.WaitForAssertion(() =>
        {
            Assert.That(revoked, Is.True);
            Assert.That(cut.FindAll("#btn-revoke-dev-alpha"), Is.Empty);
        });

        // Verify VI mode has zero English UI label leaks.
        if (cultureName == "vi")
        {
            var visible = cut.Find("#management-devices-pair").TextContent + " " + cut.Find("#management-devices-list").TextContent;
            foreach (var leakedEnglish in new[]
            {
                "Start pairing",
                "Paired devices",
                "Generate pairing code",
                "One-time pairing code",
                "Viewer",
                "Operator",
                "Administrator",
                "Active",
                "Revoked",
                "Never",
                "Revoke",
                "Cancel",
                "Refresh",
            })
            {
                Assert.That(visible, Does.Not.Contain(leakedEnglish), $"VI UI leaked English text '{leakedEnglish}'");
            }
        }

        // Verify host token was sent exclusively server-side on every bridge call and never rendered.
        Assert.That(requests.Select(r => r.Token), Has.All.EqualTo("never-leak-this-token"));
        Assert.That(cut.Markup, Does.Not.Contain("never-leak-this-token"));

        var startReq = requests.Single(r => r.Path == "/api/control/pairing/start");
        Assert.That(startReq.Body, Does.Contain("\"Operator\""));
    }

    /// <summary>Verifies pairing code newline rejection, deviceId allowlist, invalid JSON handling, clearing stale pairing on failure, Retry recovery, and role recheck.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task Hardening_RejectsInvalidIdsNewlinesAndHandlesJsonFailureRetryAndRoleDemotionAsync()
    {
        ManagementDevices.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ManagementDevices.HostTokenForTests = () => "never-leak-token";

        var step = 0;
        var pairingCall = 0;
        var revokeCalls = 0;
        using var client = new HttpClient(new StubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/revoke", StringComparison.Ordinal))
            {
                revokeCalls++;
                return OkJson("{\"revoked\":true}");
            }

            if (path == "/api/control/devices")
            {
                step++;
                if (step == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{not-json", Encoding.UTF8, "application/json"),
                    };
                }

                return OkJson(JsonSerializer.Serialize(new
                {
                    devices = new object[]
                    {
                        new
                        {
                            deviceId = "..",
                            name = "BadId",
                            role = "Viewer",
                            createdUtc = DateTimeOffset.UtcNow,
                            lastUsedUtc = (DateTimeOffset?)null,
                            revokedUtc = (DateTimeOffset?)null,
                        },
                    },
                }));
            }

            if (path == "/api/control/pairing/start")
            {
                pairingCall++;
                if (pairingCall == 1)
                {
                    return OkJson(JsonSerializer.Serialize(new
                    {
                        code = "ABCD-2345",
                        role = "Viewer",
                        expiresUtc = DateTimeOffset.UtcNow.AddMinutes(5),
                    }));
                }

                if (pairingCall == 2)
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }

                return OkJson(JsonSerializer.Serialize(new
                {
                    code = "ABCD-2345\n",
                    role = "Viewer",
                    expiresUtc = DateTimeOffset.UtcNow.AddMinutes(5),
                }));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = new BunitContext();
        context.Services.AddLogging();
        context.ComponentFactories.AddStub<Breadcrumb>();
        var auth = context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ManagementDevices>(p => p.Add(c => c.Client, client));

        // Initial invalid JSON shows unavailable card with Retry button.
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("#management-devices-launcher-unavailable"), Is.Not.Null);
            Assert.That(cut.Find("#btn-retry-devices"), Is.Not.Null);
        });

        // Retry recovers and loads the table.
        await cut.InvokeAsync(() => cut.Find("#btn-retry-devices").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#management-devices-table tbody tr"), Has.Count.EqualTo(1));
        });

        // First pairing succeeds, second fails and must clear the stale pairing code.
        await cut.InvokeAsync(() => cut.Find("#btn-start-pairing").Click());
        cut.WaitForAssertion(() => Assert.That(cut.Find("#pairing-code").TextContent.Trim(), Is.EqualTo("ABCD-2345")));

        await cut.InvokeAsync(() => cut.Find("#btn-start-pairing").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#pairing-result"), Is.Empty);
            Assert.That(cut.Find("#management-devices-error").TextContent, Does.Contain("Could not generate"));
        });

        // Third pairing code with trailing newline is rejected (\z).
        await cut.InvokeAsync(() => cut.Find("#btn-start-pairing").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#pairing-result"), Is.Empty);
            Assert.That(cut.Find("#management-devices-error").TextContent, Does.Contain("invalid pairing code"));
        });

        // Revoke with ".." deviceId is blocked before calling the bridge.
        await cut.InvokeAsync(() => cut.Find("[data-device-id='..'] button").Click());
        await cut.InvokeAsync(() => cut.Find("#btn-revoke-confirm").Click());
        Assert.That(revokeCalls, Is.EqualTo(0));
        Assert.That(cut.Find("#management-devices-error").TextContent, Does.Contain("Invalid device identifier"));

        // Demoting role causes RefreshDevicesAsync to fail closed.
        auth.SetRoles("Viewer");
        await cut.InvokeAsync(() => cut.Find("#btn-refresh-devices").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("#management-devices-forbidden"), Is.Not.Null);
        });
    }

    /// <summary>Verifies the encrypted backup recovery key card displays Main's warning text in EN/VI and persists "I saved it" confirmation.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <returns>Async test task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task RecoveryKeyCard_ShowsPlainWarningAndConfirmsSavedInEnAndViAsync(string cultureName)
    {
        SetCulture(cultureName);
        ManagementDevices.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ManagementDevices.HostTokenForTests = () => "never-leak-key-token";

        const string sampleKey = "ABCD-2345-EFGH-6789-JKLM-NPQR-STVW-XYZ2";
        const string sampleKeyId = "KEYID123";
        var saved = false;
        var revealCalls = 0;
        string? postedKeyId = null;

        using var client = new HttpClient(new StubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/control/devices" && req.Method == HttpMethod.Get)
            {
                return OkJson("{\"devices\":[]}");
            }

            if (path == "/api/control/remote-backup-key/status" && req.Method == HttpMethod.Get)
            {
                return OkJson(JsonSerializer.Serialize(new { keyId = sampleKeyId, saved }));
            }

            if (path == "/api/control/remote-backup-key" && req.Method == HttpMethod.Get)
            {
                revealCalls++;
                return OkJson(JsonSerializer.Serialize(new { key = sampleKey, keyId = sampleKeyId, saved }));
            }

            if (path == "/api/control/remote-backup-key/saved" && req.Method == HttpMethod.Post)
            {
                var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(body!);
                postedKeyId = doc.RootElement.GetProperty("keyId").GetString();
                saved = true;
                return OkJson(JsonSerializer.Serialize(new { ok = true, keyId = sampleKeyId, saved = true }));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var audit = new InMemoryAdminAuditRepository();
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddSingleton<IAdminAuditRepository>(audit);
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ManagementDevices>(p => p.Add(c => c.Client, client));

        // Initially: card and unsaved warning are visible, but key has NOT been fetched or shown.
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("#management-devices-backup-key"), Is.Not.Null);
            Assert.That(cut.Find("#remote-backup-key-id").TextContent, Does.Contain(sampleKeyId));
            Assert.That(cut.Find("#backup-key-status-unsaved"), Is.Not.Null);
            Assert.That(cut.Find("#btn-show-backup-key"), Is.Not.Null);
            Assert.That(cut.FindAll("#remote-backup-key-value"), Is.Empty);
        });
        Assert.That(revealCalls, Is.EqualTo(0));
        Assert.That(cut.Markup, Does.Not.Contain(sampleKey));

        var warning = cut.Find("#backup-key-warning").TextContent;
        if (cultureName == "vi")
        {
            Assert.That(warning, Does.Contain("Cất khóa này ở nơi khác, không phải trên máy này. Mất máy mà không có khóa thì không mở được bản sao."));
            Assert.That(cut.Find("#btn-show-backup-key").TextContent, Does.Contain("Hiện khóa"));
            Assert.That(cut.Find("#btn-confirm-backup-key-saved").TextContent, Does.Contain("Tôi đã lưu"));
        }
        else
        {
            Assert.That(warning, Does.Contain("Store this key somewhere else, not on this computer."));
            Assert.That(cut.Find("#btn-show-backup-key").TextContent, Does.Contain("Show key"));
            Assert.That(cut.Find("#btn-confirm-backup-key-saved").TextContent, Does.Contain("I saved it"));
        }

        // Click "Show key" -> loads key, wraps across lines, and writes a keyless audit entry.
        await cut.InvokeAsync(() => cut.Find("#btn-show-backup-key").Click());
        cut.WaitForAssertion(() =>
        {
            var keyBox = cut.Find("#remote-backup-key-value");
            Assert.That(keyBox.TextContent.Trim(), Is.EqualTo(sampleKey));
            Assert.That(keyBox.GetAttribute("style"), Does.Contain("overflow-wrap: anywhere"));
        });
        Assert.That(revealCalls, Is.EqualTo(1));
        var (auditItems, _) = await audit.ReadAsync(0, 10);
        Assert.That(auditItems, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(auditItems[0].Operation, Is.EqualTo("ViewRemoteBackupKey"));
            Assert.That(auditItems[0].ArgumentsJson, Does.Contain(sampleKeyId).And.Not.Contain(sampleKey));
            Assert.That(auditItems[0].ResultJson, Does.Not.Contain(sampleKey));
        });

        // Click "Copy key" — JSInterop handles clipboard write cleanly.
        await cut.InvokeAsync(() => cut.Find("#btn-copy-backup-key").Click());

        // Leaving the page clears the revealed key from screen/state.
        var nav = context.Services.GetRequiredService<NavigationManager>();
        await cut.InvokeAsync(() => nav.NavigateTo("/other"));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#remote-backup-key-value"), Is.Empty));

        // Click "I saved it" -> calls /api/control/remote-backup-key/saved, updates badge, and uses 'bên ngoài máy này'.
        await cut.InvokeAsync(() => cut.Find("#btn-confirm-backup-key-saved").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(postedKeyId, Is.EqualTo(sampleKeyId));
            Assert.That(cut.Find("#backup-key-status-saved"), Is.Not.Null);
            Assert.That(cut.Find("#btn-confirm-backup-key-saved").HasAttribute("disabled"), Is.True);
            if (cultureName == "vi")
            {
                Assert.That(cut.Find("#management-devices-message").TextContent, Does.Contain("bên ngoài máy này").And.Not.Contain("bên ngoài máy chủ này"));
            }
        });
        Assert.That(cut.Markup, Does.Not.Contain("never-leak-key-token"));
    }

    private static void SetCulture(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
    }

    private static HttpResponseMessage OkJson(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this.Messages);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(ConcurrentQueue<(LogLevel Level, string Message)> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (this.IsEnabled(logLevel))
                {
                    messages.Enqueue((logLevel, formatter(state, exception)));
                }
            }
        }
    }
}
