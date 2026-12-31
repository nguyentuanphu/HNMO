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
using HNMO.DataModel.Configuration;
using HNMO.Integrity;
using HNMO.Persistence;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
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
    public async Task FetchPresets_FailClosedWhenOff_AndHandlesSlowHubTimeout()
    {
        EffectiveFeaturePolicyState? policy = null;
        var handler = new RecordingPresetsHandler();
        var offClient = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", handler);
        Assert.That(await offClient.FetchPresetsAsync(), Is.Null);
        Assert.That(handler.Requests, Is.Empty);

        var now = DateTimeOffset.UtcNow;
        policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var slowClient = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new NeverAnsweringHandler(), TimeSpan.FromMilliseconds(50));
        Assert.That(await slowClient.FetchPresetsAsync(), Is.Null);
    }

    [Test]
    public async Task HubBrainStatus_ListsPresetsWithSeason_AppliesAndRollsBackOldValues()
    {
        var now = DateTimeOffset.UtcNow;
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [HubBrainSyncClient.PresetLibraryFeatureId],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");

        var config = new GameConfiguration
        {
            ExperienceRate = 1.0f,
            MaximumLevel = 400,
            ShouldDropMoney = true,
        };
        int saveCount = 0;
        var contextMock = new Mock<IContext>();
        contextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                saveCount++;
                return ValueTask.FromResult(true);
            });
        var dataSourceMock = new Mock<IDataSource<GameConfiguration>>();
        dataSourceMock.Setup(d => d.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(config));
        dataSourceMock.Setup(d => d.GetContextAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(contextMock.Object));

        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hb-presets-{Guid.NewGuid():N}.json");
        try
        {
            var client = new HubBrainSyncClient(() => policy, () => "https://hnmo.au", new RecordingPresetsHandler());
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(new HubBrainLaunchpadService(tempFile));
            ctx.Services.AddSingleton(client);
            ctx.Services.AddSingleton(dataSourceMock.Object);

            var cut = ctx.Render<HubBrainStatus>();
            Assert.That(cut.Find("#hub-brain-presets-list").TextContent, Does.Contain("Weekend x5"));
            Assert.That(cut.Find("#hub-brain-presets-list").TextContent, Does.Contain("s6.3"));

            await cut.Find("#hub-brain-preset-apply-weekend-x5").ClickAsync();
            Assert.That(config.ExperienceRate, Is.EqualTo(5.0f));
            Assert.That(config.MaximumLevel, Is.EqualTo(350));
            Assert.That(saveCount, Is.EqualTo(1));

            await cut.Find("#hub-brain-preset-rollback-btn").ClickAsync();
            Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));
            Assert.That(config.MaximumLevel, Is.EqualTo(400));
            Assert.That(saveCount, Is.EqualTo(2));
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

    private sealed class RecordingPresetsHandler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "presets": [
                        {
                          "presetId": "p1",
                          "slug": "weekend-x5",
                          "title": { "en": "Weekend x5", "vi": "Cuối tuần x5" },
                          "description": { "en": "5x EXP", "vi": "EXP x5" },
                          "realm": "s6.3",
                          "settingsPatch": {
                            "rates.exp_multiplier": 5,
                            "rates.maximum_level": 350
                          }
                        }
                      ]
                    }
                    """,
                    Encoding.UTF8,
                    "application/json"),
            });
        }
    }

}
