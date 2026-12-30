// <copyright file="HubBrainSyncAndRedactTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Threading.Tasks;
using HNMO.Web.AdminPanel.Services;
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
}
