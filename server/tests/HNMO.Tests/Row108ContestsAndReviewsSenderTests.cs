// <copyright file="Row108ContestsAndReviewsSenderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using NUnit.Framework;

/// <summary>
/// Verifies row 108: <see cref="DeveloperHub.SubmitContestStandingAsync"/> is off by default,
/// posts to <c>/api/contests/submit</c> matching <c>hnmobug/netlify/functions/contests.mts</c>,
/// and sends aggregate counts only (zero player names).
/// </summary>
[TestFixture]
public sealed class Row108ContestsAndReviewsSenderTests
{
    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri, string Body)> Calls { get; } = [];

        public string ContestsJson { get; set; } = "{\"contests\":[]}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            this.Calls.Add((request.Method, request.RequestUri, body));
            var responseJson = request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/api/contests"
                ? this.ContestsJson
                : "{\"ok\":true}";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
            };
        }
    }

    /// <summary>When disabled (default), sends zero HTTP requests.</summary>
    [Test]
    public async Task SubmitContestStanding_DefaultOff_SendsNothingAsync()
    {
        using var handler = new CapturingHandler();
        using var http = new HttpClient(handler);

        var res = await DeveloperHub.SubmitContestStandingAsync(
            contestId: "weekly-boss",
            serverCode: "hnmo-s6",
            serverName: "HNMO S6",
            season: "s6",
            score: 42,
            label: "Points",
            hubBaseUrl: "https://hub.example.test",
            client: http).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.Ok, Is.False);
            Assert.That(handler.Calls, Is.Empty);
        });
    }

    /// <summary>When enabled, posts exact contests.mts payload to /api/contests/submit with EN/VI labels and no player names.</summary>
    [Test]
    public async Task SubmitContestStanding_Enabled_PostsExactHubContractWithoutPlayerNamesAsync()
    {
        using var handler = new CapturingHandler();
        using var http = new HttpClient(handler);
        var previousHubEnv = Environment.GetEnvironmentVariable(HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        try
        {
            var res = await DeveloperHub.SubmitContestStandingAsync(
                contestId: "weekly-boss",
                serverCode: "hnmo-s6",
                serverName: "HNMO S6",
                season: "s6",
                score: 120,
                label: "Boss Kills",
                hubBaseUrl: "https://hub.example.test",
                client: http,
                accountToken: "test-token",
                enabled: true,
                machine: "0011223344556677",
                labelVi: "Hạ Boss",
                badgeId: "top1").ConfigureAwait(false);

            Assert.That(res.Ok, Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName, previousHubEnv);
        }
        Assert.That(handler.Calls, Has.Count.EqualTo(1));
        Assert.That(handler.Calls[0].Uri?.AbsolutePath, Is.EqualTo("/api/contests/submit"));

        using var doc = JsonDocument.Parse(handler.Calls[0].Body);
        var root = doc.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("machine").GetString(), Is.EqualTo("0011223344556677"));
            Assert.That(root.GetProperty("contestId").GetString(), Is.EqualTo("weekly-boss"));
            Assert.That(root.GetProperty("serverCode").GetString(), Is.EqualTo("hnmo-s6"));
            Assert.That(root.GetProperty("displayScore").GetInt32(), Is.EqualTo(120));
            Assert.That(root.GetProperty("metricLabel").GetProperty("en").GetString(), Is.EqualTo("Boss Kills"));
            Assert.That(root.GetProperty("metricLabel").GetProperty("vi").GetString(), Is.EqualTo("Hạ Boss"));
            Assert.That(root.GetProperty("badgeId").GetString(), Is.EqualTo("top1"));
            Assert.That(root.TryGetProperty("playerName", out _), Is.False);
            Assert.That(root.TryGetProperty("players", out _), Is.False);
        });
    }

    /// <summary>HubContestStandingPlugIn has a single public parameterless ctor, no token fields in config, checks open contests first, and sends aggregate counts only.</summary>
    [Test]
    public async Task HubContestStandingPlugIn_SinglePublicCtor_AndSendsOnlyWhenEnabledAsync()
    {
        var plugInType = typeof(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn);
        var cfgType = typeof(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingConfiguration);
        var ctors = plugInType.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        Assert.Multiple(() =>
        {
            Assert.That(ctors, Has.Length.EqualTo(1));
            Assert.That(ctors[0].GetParameters(), Is.Empty);
            Assert.That(cfgType.GetProperty("MachineId"), Is.Null);
            Assert.That(cfgType.GetProperty("AccountToken"), Is.Null);
            Assert.That(cfgType.GetProperty("HubBaseUrl"), Is.Null);
        });

        using var handler = new CapturingHandler();
        using var http = new HttpClient(handler);
        var plugIn = new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn(() => http);

        // Default OFF -> sends nothing
        var offRes = await plugIn.SendStandingAsync("bloodcastle", 7, "s6", "hnmo-s6-s1", new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingConfiguration()).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(offRes.Ok, Is.False);
            Assert.That(handler.Calls, Is.Empty);
        });

        // Enabled, but Hub has no open contest for event-bloodcastle -> no POST
        var noOpenRes = await plugIn.SendStandingAsync(
            "bloodcastle",
            7,
            "s6",
            "hnmo-s6-s1",
            new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingConfiguration { Enabled = true }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(noOpenRes.Ok, Is.False);
            Assert.That(noOpenRes.Error, Is.EqualTo("no-open-contest"));
            Assert.That(handler.Calls.TrueForAll(c => c.Method == HttpMethod.Get), Is.True);
            Assert.That(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn.LastStatus?.Outcome, Is.EqualTo("no-open-contest"));
            Assert.That(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn.HasOpenContest(
                System.Text.Json.Nodes.JsonNode.Parse("{\"contests\":[{\"contestId\":\"event-bloodcastle\",\"status\":\"open\"}]}"),
                "event-bloodcastle"), Is.True);
            Assert.That(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn.HasOpenContest(
                System.Text.Json.Nodes.JsonNode.Parse("{\"contests\":[{\"contestId\":\"event-bloodcastle\",\"status\":\"closed\"}]}"),
                "event-bloodcastle"), Is.False);
            Assert.That(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn.ResolveServerCode(
                new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingConfiguration(), "s9", null), Is.EqualTo("hnmo-s9"));
            Assert.That(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn.ResolveServerCode(
                new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingConfiguration { ServerCode = "HNMO-S9-S2" }, "s9", null), Is.EqualTo("hnmo-s9-s2"));
        });
    }
}
