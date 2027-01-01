// <copyright file="Batch67HostSettingsEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Parties;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>End-to-end tests for Batch #67 administrator-only host settings and setup wizard endpoints.</summary>
[TestFixture]
internal sealed class Batch67HostSettingsEndpointTests
{
    /// <summary>Verifies authorization gating (401/403), 503 when no GameContext is live, voice TURN stripping, bot store updates, restart banner, and setup wizard validation/save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostSettingsEndpointsEnforceAuthAndWireBatch65And66ServicesAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-b67-web-{Guid.NewGuid():N}");
        var checklistPath = Path.Combine(tempDir, "setup-checklist.json");
        try
        {
            var voiceStore = new InMemoryStateStore();
            var botStore = new InMemoryStateStore();
            var voiceService = new PartyVoiceRelayService(voiceStore, "voice.json");
            var botService = new BotStoreService(botStore, new BotStoreConfiguration { FileName = "bot.json" });
            var restartTracker = new HostRestartTracker();
            restartTracker.CaptureBaseline(new Dictionary<string, string?>
            {
                ["DatabaseHost"] = "127.0.0.1",
                ["ActiveSeasons"] = "s6",
            });

            var builder = WebApplication.CreateBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:SetupChecklistPath"] = checklistPath,
                ["Database:Host"] = "10.0.0.9",
                ["ActiveSeasons"] = "s6",
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            builder.Services.AddSingleton(voiceService);
            builder.Services.AddSingleton(botService);
            builder.Services.AddSingleton(restartTracker);
            builder.Services.AddAdminPanel(builder.Configuration);
            builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>("Batch67TestAuth", _ => { });
            builder.Services.PostConfigure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = "Batch67TestAuth";
                o.DefaultChallengeScheme = AdminAuthenticationDefaults.AuthenticationScheme;
            });

            await using var app = builder.Build();
            app.MapAdminPanel();
            await app.StartAsync().ConfigureAwait(false);
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };

                // Unauthenticated & Viewer rejected on admin-only endpoint.
                using var unauth = await client.GetAsync(HnmoWebRoutes.HostRestartBanner).ConfigureAwait(false);
                Assert.That(unauth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

                using var viewerReq = new HttpRequestMessage(HttpMethod.Get, HnmoWebRoutes.HostRestartBanner);
                viewerReq.Headers.Add("X-Test-Role", nameof(AdminRole.Viewer));
                using var viewerRes = await client.SendAsync(viewerReq).ConfigureAwait(false);
                Assert.That(viewerRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

                // Helper for admin requests.
                async Task<HttpResponseMessage> SendAdminAsync(HttpMethod method, string url, object? body = null)
                {
                    using var req = new HttpRequestMessage(method, url);
                    req.Headers.Add("X-Test-Role", nameof(AdminRole.Administrator));
                    if (body is not null)
                    {
                        req.Content = JsonContent.Create(body);
                    }

                    return await client.SendAsync(req).ConfigureAwait(false);
                }

                // Castle Siege skill switch reports 503 cleanly when no live GameContext is running.
                using var siege = await SendAdminAsync(HttpMethod.Get, HnmoWebRoutes.HostCastleSiegeSkills).ConfigureAwait(false);
                Assert.That(siege.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

                // Party voice strips turn: and deduplicates stun:.
                using var voicePut = await SendAdminAsync(
                    HttpMethod.Put,
                    HnmoWebRoutes.HostPartyVoiceSettings,
                    new { enabled = true, stunUrls = new[] { "stun:a.example:3478", "stun:a.example:3478", "turn:b.example:3478" } }).ConfigureAwait(false);
                Assert.That(voicePut.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var voiceDoc = JsonDocument.Parse(await voicePut.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(voiceDoc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
                Assert.That(voiceDoc.RootElement.GetProperty("stunUrls").GetArrayLength(), Is.EqualTo(1));

                // Bot store settings update cleanly.
                using var botPut = await SendAdminAsync(
                    HttpMethod.Put,
                    HnmoWebRoutes.HostBotStoreSettings,
                    new { enabled = true, normalDailyAccountCap = 7, timeZoneId = "UTC" }).ConfigureAwait(false);
                Assert.That(botPut.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var botDoc = JsonDocument.Parse(await botPut.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(botDoc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
                Assert.That(botDoc.RootElement.GetProperty("normalDailyAccountCap").GetInt32(), Is.EqualTo(7));

                // Restart banner fires for changed Database:Host.
                using var bannerRes = await SendAdminAsync(HttpMethod.Get, HnmoWebRoutes.HostRestartBanner).ConfigureAwait(false);
                Assert.That(bannerRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var bannerDoc = JsonDocument.Parse(await bannerRes.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(bannerDoc.RootElement.GetProperty("showBanner").GetBoolean(), Is.True);

                // Cancel endpoint reports false cleanly when no countdown is active.
                using var cancelIdle = await SendAdminAsync(HttpMethod.Post, HnmoWebRoutes.HostPlannedRestartCancel).ConfigureAwait(false);
                Assert.That(cancelIdle.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var cancelIdleDoc = JsonDocument.Parse(await cancelIdle.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(cancelIdleDoc.RootElement.GetProperty("cancelled").GetBoolean(), Is.False);

                // Planned restart (immediate) returns noticeEn/noticeVi and does NOT clear the restart banner.
                using var restartRes = await SendAdminAsync(HttpMethod.Post, HnmoWebRoutes.HostPlannedRestart, new { minutesUntilRestart = 0, saveAllPlayers = true, reason = "test" }).ConfigureAwait(false);
                Assert.That(restartRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var restartDoc = JsonDocument.Parse(await restartRes.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(restartDoc.RootElement.GetProperty("bannerCleared").GetBoolean(), Is.False);
                Assert.That(restartDoc.RootElement.GetProperty("noticeEn").GetString(), Does.Contain("restarting now"));
                Assert.That(restartDoc.RootElement.GetProperty("noticeVi").GetString(), Does.Contain("khởi động lại ngay"));

                using var bannerAfter = await SendAdminAsync(HttpMethod.Get, HnmoWebRoutes.HostRestartBanner).ConfigureAwait(false);
                using var bannerAfterDoc = JsonDocument.Parse(await bannerAfter.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(bannerAfterDoc.RootElement.GetProperty("showBanner").GetBoolean(), Is.True);

                // Setup wizard: blocks finish without custom server name, accepts valid name + completes without force-checking Safety.
                using var failFinish = await SendAdminAsync(HttpMethod.Put, HnmoWebRoutes.HostSetupWizard, new { complete = true }).ConfigureAwait(false);
                Assert.That(failFinish.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

                using var validatePlaceholder = await SendAdminAsync(HttpMethod.Post, HnmoWebRoutes.HostSetupWizardValidate, new { serverName = "HNMO Server" }).ConfigureAwait(false);
                using var validateDoc = JsonDocument.Parse(await validatePlaceholder.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(validateDoc.RootElement.GetProperty("isValid").GetBoolean(), Is.False);

                using var finishOk = await SendAdminAsync(
                    HttpMethod.Put,
                    HnmoWebRoutes.HostSetupWizard,
                    new { serverName = "Valoria MU", outboundEmailEnabled = false, smtpPassword = "secret", skipGoogleSignIn = true, complete = true }).ConfigureAwait(false);
                Assert.That(finishOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var finishDoc = JsonDocument.Parse(await finishOk.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(finishDoc.RootElement.GetProperty("checklist").GetProperty("completedOnce").GetBoolean(), Is.True);
                Assert.That(finishDoc.RootElement.GetProperty("checklist").GetProperty("googleClientId").ValueKind, Is.EqualTo(JsonValueKind.Null));
            }
            finally
            {
                await app.StopAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class TestHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!this.Request.Headers.TryGetValue("X-Test-Role", out var role) || string.IsNullOrWhiteSpace(role))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "test-user"), new Claim(ClaimTypes.Role, role.ToString())],
                this.Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), this.Scheme.Name)));
        }
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var current = this._items.TryGetValue(key, out var value) ? value as T : null;
            var next = updater(current);
            this._items[key] = next;
            return next;
        }
    }
}
