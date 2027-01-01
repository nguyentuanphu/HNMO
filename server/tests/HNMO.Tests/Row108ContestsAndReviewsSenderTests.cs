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
        public List<(Uri? Uri, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            this.Calls.Add((request.RequestUri, body));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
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

    /// <summary>HubContestStandingPlugIn has a single public parameterless ctor and sends aggregate counts only when enabled.</summary>
    [Test]
    public async Task HubContestStandingPlugIn_SinglePublicCtor_AndSendsOnlyWhenEnabledAsync()
    {
        var ctors = typeof(HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn)
            .GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        Assert.Multiple(() =>
        {
            Assert.That(ctors, Has.Length.EqualTo(1));
            Assert.That(ctors[0].GetParameters(), Is.Empty);
        });

        using var handler = new CapturingHandler();
        using var http = new HttpClient(handler);
        var plugIn = new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingPlugIn(() => http);

        // Default OFF -> sends nothing
        var offRes = await plugIn.SendStandingAsync("bloodcastle", 7, "s6", new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingConfiguration()).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(offRes.Ok, Is.False);
            Assert.That(handler.Calls, Is.Empty);
        });

        // Enabled -> sends aggregate finisher count only
        var onRes = await plugIn.SendStandingAsync(
            "bloodcastle",
            7,
            "s6",
            new HNMO.GameLogic.PlugIns.HubContests.HubContestStandingConfiguration
            {
                Enabled = true,
                ServerCode = "hnmo-s6",
                MachineId = "0011223344556677",
                HubBaseUrl = "https://hub.example.test",
                AccountToken = "test-token",
            }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(onRes.Ok, Is.True);
            Assert.That(handler.Calls, Has.Count.EqualTo(1));
            Assert.That(handler.Calls[0].Uri?.AbsolutePath, Is.EqualTo("/api/contests/submit"));
            Assert.That(handler.Calls[0].Body, Does.Contain("\"displayScore\":7"));
            Assert.That(handler.Calls[0].Body, Does.Not.Contain("playerName"));
        });
    }
}
