// <copyright file="HubBrainSyncAndRedactTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

[TestFixture]
public sealed class HubBrainSyncAndRedactTests
{
    [Test]
    public void ScrubAndCap_RedactsSecretsEmailsIpsPaths_And_Enforces10KbCap()
    {
        string fakeIp = string.Join('.', "10", "20", "30", "40");
        string fakeEmail = "hostowner" + "@example.test";
        string fakeToken = "Bearer " + "abc123.xyz789";
        string fakeWinPath = "Z:" + @"\Builds\HNMO\save\logs\app.log";
        string fakeUncPath = @"\\Mac\Home\Downloads\HNMO";

        string raw = $"api_key=supersecret123 {fakeToken} user={fakeEmail} ip={fakeIp} path={fakeWinPath} unc={fakeUncPath}\n"
                     + new string('A', 12_000);

        var scrubbed = DiagnosticRedactor.ScrubAndCap(raw);
        Assert.That(scrubbed.ByteLength, Is.LessThanOrEqualTo(DiagnosticRedactor.MaxPayloadBytes));
        Assert.That(scrubbed.Truncated, Is.True);
        Assert.That(scrubbed.RedactionCount, Is.GreaterThanOrEqualTo(5));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain("supersecret123"));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain("abc123.xyz789"));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain(fakeEmail));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain(fakeIp));
        Assert.That(scrubbed.ScrubbedText, Does.Not.Contain(@"\\Mac\Home"));
    }

    [Test]
    public async Task SyncAndMobileDashboardRelay_EnforcesDefaultOff_And_5MinuteTtl()
    {
        var client = new HubBrainSyncClient();
        Assert.That(client.IsEnabled(HubBrainPackKind.PresetPack), Is.False);
        Assert.That(await client.SyncPackAsync(HubBrainPackKind.PresetPack, _ => Task.FromResult(true)), Is.False);

        client.ApplyFeaturePolicySwitch(HubBrainPackKind.PresetPack, true);
        Assert.That(await client.SyncPackAsync(HubBrainPackKind.PresetPack, _ => Task.FromResult(true)), Is.True);

        var now = DateTimeOffset.Parse("2026-12-30T09:10:00Z");

        // Kill-switch OFF rejects restart
        var cmd = new MobileDashboardRelayCommand("cmd1", "restart_season", now, now.AddMinutes(3));
        var disabled = await HubBrainSyncClient.HandleMobileDashboardRelayAsync(false, cmd, now, (_, _, _) => Task.FromResult(true));
        Assert.That(disabled.Executed, Is.False);

        // TTL > 5 minutes rejected
        var tooLongTtl = new MobileDashboardRelayCommand("cmd2", "restart_season", now, now.AddMinutes(6));
        var expiredRes = await HubBrainSyncClient.HandleMobileDashboardRelayAsync(true, tooLongTtl, now, (_, _, _) => Task.FromResult(true));
        Assert.That(expiredRes.Executed, Is.False);
        Assert.That(expiredRes.Code, Is.EqualTo("command_expired"));

        // Valid restart (<= 5m TTL) dispatches 10s countdown
        var okRestart = await HubBrainSyncClient.HandleMobileDashboardRelayAsync(true, cmd, now, (_, _, _) => Task.FromResult(true));
        Assert.That(okRestart.Executed, Is.True);
        Assert.That(okRestart.RestartCountdownSeconds, Is.EqualTo(10));
    }

    [Test]
    public void HubEndpointMapping_And_DiRegistration_FollowHubPolicyFailClosed()
    {
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.PresetPack), Is.EqualTo("/api/presets"));
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.HolidayPack), Is.EqualTo("/api/seasonal-packs"));
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.BrandPack), Is.Null);
        Assert.That(HubBrainSyncClient.GetHubEndpointPath(HubBrainPackKind.ReputationFeed), Is.Null);

        var services = new ServiceCollection();
        services.AddAdminPanel110Services();
        using var provider = services.BuildServiceProvider();
        Assert.That(provider.GetService<HubBrainSyncClient>(), Is.Not.Null);
    }

    [Test]
    public async Task FetchPackJson_And_SmartDiagnostics_FailClosedWhenOff_AndHitRealPathsWhenEnabled()
    {
        var handler = new RecordingHandler();
        EffectiveFeaturePolicyState? policy = null;
        var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", handler);

        // 1. Missing/unverified policy: fail-closed, 0 HTTP calls
        Assert.That(await client.FetchPackJsonAsync(HubBrainPackKind.PresetPack), Is.Null);
        Assert.That(await client.SubmitSmartDiagnosticsAsync("""{"schemaVersion":1}"""), Is.Null);
        Assert.That(handler.Requests, Is.Empty);

        // 2. Verified policy with preset-library + smart-diagnostics ON
        var now = DateTimeOffset.UtcNow;
        policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures:
            [
                HubBrainSyncClient.PresetLibraryFeatureId,
                HubBrainSyncClient.SmartDiagnosticsFeatureId,
            ],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var presetsJson = await client.FetchPackJsonAsync(HubBrainPackKind.PresetPack);
        Assert.That(presetsJson, Does.Contain("presets"));
        Assert.That(await client.FetchPackJsonAsync(HubBrainPackKind.BrandPack), Is.Null);
        Assert.That(await client.FetchPackJsonAsync(HubBrainPackKind.ReputationFeed), Is.Null);

        // Reject unredacted payload without sending
        Assert.That(await client.SubmitSmartDiagnosticsAsync("""{"email":"admin@example.test"}"""), Is.Null);

        // Send valid redacted payload to /api/smart-diagnostics
        var diagResult = await client.SubmitSmartDiagnosticsAsync("""{"schemaVersion":1,"redacted":true}""");
        Assert.That(diagResult, Is.Not.Null);
        Assert.That(diagResult!.HealthScore, Is.EqualTo(84));
        Assert.That(handler.Requests.Count, Is.EqualTo(2));
        Assert.That(handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/api/presets"));
        Assert.That(handler.Requests[1].Uri.AbsolutePath, Is.EqualTo("/api/smart-diagnostics"));
    }

    [Test]
    public void SmartDiagnosticsPage_SendsExactDisplayedPayloadOnlyWhenHubSwitchEnabled()
    {
        var handler = new RecordingHandler();
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.SmartDiagnosticsFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", handler);
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(client);

        var cut = ctx.Render<SmartDiagnostics>();
        Assert.That(cut.Find("#smart-diagnostics-hub-notice").TextContent, Does.Contain("redacted preview text"));
        var displayedPayload = cut.Find("#redacted-payload-preview").TextContent;
        cut.Find("#quick-diagnose-btn").Click();

        Assert.That(handler.Requests.Count, Is.EqualTo(1));
        Assert.That(handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/api/smart-diagnostics"));
        Assert.That(
            handler.Requests[0].Body!.Replace("\r\n", "\n"),
            Is.EqualTo(displayedPayload.Replace("\r\n", "\n")));
        Assert.That(cut.Find("#health-score-value").TextContent, Does.Contain("84 / 100"));
        Assert.That(cut.Find("#smart-diagnostics-hub-findings").TextContent, Does.Contain("DIAG_LOW_DISK"));
    }

    [Test]
    public async Task SlowHub_DoesNotThrow_ReturnsNull_AndShowsDidNotAnswerOnPage()
    {
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.SmartDiagnosticsFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var client = new HubBrainSyncClient(
            () => policy,
            () => "https://hnmo.au",
            new NeverAnsweringHandler(),
            TimeSpan.FromMilliseconds(50));

        var direct = await client.SubmitSmartDiagnosticsAsync("""{"schemaVersion":1,"redacted":true}""");
        Assert.That(direct, Is.Null);

        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(client);

        var cut = ctx.Render<SmartDiagnostics>();
        await cut.Find("#quick-diagnose-btn").ClickAsync();

        cut.WaitForAssertion(() =>
            Assert.That(cut.Find("#smart-diagnostics-hub-timeout").TextContent, Does.Contain("The Hub did not answer.")));
    }

    [Test]
    public void HubBrainStatus_FetchesPresetsAndSeasonalPacksOnOpenWhenEnabled()
    {
        var handler = new RecordingHandler();
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures:
            [
                HubBrainSyncClient.PresetLibraryFeatureId,
                HubBrainSyncClient.HolidaySchedulerFeatureId,
            ],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hb-{Guid.NewGuid():N}.json");
        try
        {
            var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", handler);
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(new HubBrainLaunchpadService(tempFile));
            ctx.Services.AddSingleton(client);

            var cut = ctx.Render<HubBrainStatus>();
            Assert.That(handler.Requests.Count, Is.EqualTo(2));
            Assert.That(handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/api/presets"));
            Assert.That(handler.Requests[1].Uri.AbsolutePath, Is.EqualTo("/api/seasonal-packs"));
            Assert.That(cut.Find("#hub-brain-presets-status").TextContent, Does.Contain("Hub Presets: ready"));
            Assert.That(cut.Find("#hub-brain-seasonal-status").TextContent, Does.Contain("Hub Seasonal Packs: ready"));
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }

    private sealed class NeverAnsweringHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(Uri Uri, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            this.Requests.Add((request.RequestUri!, body));

            if (request.RequestUri!.AbsolutePath == "/api/presets")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"presets":[]}""", Encoding.UTF8, "application/json"),
                };
            }

            if (request.RequestUri!.AbsolutePath == "/api/seasonal-packs")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"packs":[]}""", Encoding.UTF8, "application/json"),
                };
            }

            if (request.RequestUri!.AbsolutePath == "/api/smart-diagnostics")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"schemaVersion":1,"healthScore":84,"checkedAtUtc":"2026-12-31T12:00:00Z","findings":[{"findingCode":"DIAG_LOW_DISK","severity":"warn","videoGuideId":"g30-top-5-quick-fixes","summary":{"en":"Free disk space is low.","vi":"Dung lượng đĩa trống thấp."}}]}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
