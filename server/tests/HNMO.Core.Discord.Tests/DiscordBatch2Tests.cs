// <copyright file="DiscordBatch2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using HNMO.DataModel.Entities;
using HNMO.Discord;
using HNMO.Discord.Provisioning;
using NUnit.Framework;

/// <summary>Unit tests for <see cref="HNMO.Discord"/> Batch 2 (routing, dedup, queues, webhook HTTP, flood guard, hierarchy, revocations).</summary>
[TestFixture]
public sealed class DiscordBatch2Tests
{
    /// <summary>Verifies <see cref="DiscordChannelRouting"/> layout discovery, overrides, and delivery routes (§5.1).</summary>
    [Test]
    public void ChannelRoutingAndDeliveryRoutesMatchSpec()
    {
        var layout = DiscordServerLayout.LoadDefault();
        var discovered = new Dictionary<string, ulong>
        {
            ["announcements"] = 100,
            ["events"] = 101,
            ["server-status"] = 102,
            ["world-news"] = 103,
            ["world-chat"] = 104,
        };

        var botSettings = new DiscordBotSettings
        {
            Token = "tok",
            StatusChannelId = 999,
            Channels = { [DiscordChannelCategory.Events] = 555 },
        };

        var routing = DiscordChannelRouting.Build(layout, discovered, botSettings);
        Assert.That(routing.GetChannelId(DiscordChannelCategory.Notices), Is.EqualTo(100UL));
        Assert.That(routing.GetChannelId(DiscordChannelCategory.Events), Is.EqualTo(555UL));
        Assert.That(routing.GetChannelId(DiscordChannelCategory.CastleSiege), Is.EqualTo(101UL));
        Assert.That(routing.GetChannelId(DiscordChannelCategory.WorldNews), Is.EqualTo(103UL));
        Assert.That(routing.StatusChannelId, Is.EqualTo(999UL));
        Assert.That(routing.WorldChatChannelId, Is.EqualTo(104UL));

        var settings = new DiscordSettings
        {
            Bot = botSettings,
            DisabledNotifications = [DiscordChannelCategory.Notices],
            Webhooks =
            {
                [DiscordChannelCategory.Notices] = "https://discord.com/api/webhooks/1/a",
                [DiscordChannelCategory.StaffAlerts] = "https://discord.com/api/webhooks/2/b",
            },
        };

        Assert.That(DiscordChannelRouting.ResolveDeliveryRoute(settings, routing, true, DiscordChannelCategory.Notices), Is.EqualTo(((ulong?)null, (string?)null)));
        Assert.That(DiscordChannelRouting.ResolveDeliveryRoute(settings, routing, true, DiscordChannelCategory.Events), Is.EqualTo(((ulong?)555UL, (string?)null)));
        Assert.That(DiscordChannelRouting.ResolveDeliveryRoute(settings, routing, true, DiscordChannelCategory.StaffAlerts), Is.EqualTo(((ulong?)null, "https://discord.com/api/webhooks/2/b")));
        Assert.That(DiscordChannelRouting.ResolveDeliveryRoute(settings, routing, false, DiscordChannelCategory.Events), Is.EqualTo(((ulong?)null, (string?)null)));
    }

    /// <summary>Verifies <see cref="DiscordEventDeduplicator"/> minute-bucket dedup and 1-hour expiry (§5.2).</summary>
    [Test]
    public void EventDeduplicatorDeduplicatesWithinHour()
    {
        var dedup = new DiscordEventDeduplicator();
        var enter = new DateTime(2026, 12, 28, 12, 0, 15, DateTimeKind.Utc);
        var now = new DateTime(2026, 12, 28, 11, 55, 0, DateTimeKind.Utc);

        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter, now), Is.True);
        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter.AddSeconds(30), now.AddSeconds(5)), Is.False);
        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter, now.AddHours(1).AddSeconds(1)), Is.True);
    }

    /// <summary>Verifies <see cref="DiscordEmbedPayload.BatchEmbeds"/> splits at 10 embeds and 6000 total chars (§5.3).</summary>
    [Test]
    public void EmbedBatchingSplitsAtCountAndCharacterLimits()
    {
        var now = DateTime.UtcNow;
        var embeds = Enumerable.Range(0, 11)
            .Select(i => new DiscordEmbedPayload($"T{i}", "D", 0, now))
            .ToList();
        var byCount = DiscordEmbedPayload.BatchEmbeds(embeds);
        Assert.That(byCount, Has.Count.EqualTo(2));
        Assert.That(byCount[0], Has.Count.EqualTo(10));
        Assert.That(byCount[1], Has.Count.EqualTo(1));

        var large = new DiscordEmbedPayload("T", new string('a', 3500), 0, now);
        var bySize = DiscordEmbedPayload.BatchEmbeds([large, large]);
        Assert.That(bySize, Has.Count.EqualTo(2));

        var oversized = new DiscordEmbedPayload(new string('T', 400), new string('D', 5000), 0, now, new string('F', 3000));
        var clamped = oversized.Limit();
        Assert.That(clamped.Title.Length, Is.EqualTo(DiscordFormatting.MaxTitleLength));
        Assert.That(clamped.Description.Length, Is.EqualTo(DiscordFormatting.MaxDescriptionLength));
        Assert.That(clamped.Footer!.Length, Is.EqualTo(DiscordEmbedPayload.MaxTotalTextLength - DiscordFormatting.MaxTitleLength - DiscordFormatting.MaxDescriptionLength));
        Assert.That(clamped.TextLength, Is.EqualTo(DiscordEmbedPayload.MaxTotalTextLength));
    }

    /// <summary>Verifies <see cref="DiscordFloodGuard"/> sliding window and <see cref="DiscordRoleHierarchy"/> (§5.6, §5.8).</summary>
    [Test]
    public void FloodGuardAndRoleHierarchyWork()
    {
        var guard = new DiscordFloodGuard(2);
        var t0 = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(guard.TryRegister(1UL, t0), Is.True);
        Assert.That(guard.TryRegister(1UL, t0.AddSeconds(10)), Is.True);
        Assert.That(guard.TryRegister(1UL, t0.AddSeconds(20)), Is.False);
        Assert.That(guard.TryRegister(1UL, t0.AddSeconds(60)), Is.True);

        var roles = new List<(ulong Id, string Name, int Position)>
        {
            (10UL, "BotRole", 5),
            (20UL, "Linked Player", 5),
            (30UL, "Higher", 6),
        };
        Assert.That(DiscordRoleHierarchy.Evaluate("Linked Player", roles, new HashSet<ulong> { 10UL }), Is.EqualTo(DiscordRoleState.Assignable));
        Assert.That(DiscordRoleHierarchy.Evaluate("Higher", roles, new HashSet<ulong> { 10UL }), Is.EqualTo(DiscordRoleState.AboveBot));
        Assert.That(DiscordRoleHierarchy.Evaluate("Missing", roles, new HashSet<ulong> { 10UL }), Is.EqualTo(DiscordRoleState.Missing));
    }

    /// <summary>Verifies <see cref="DiscordHostedChannelHelper"/> naming and 500-overwrite cap (§5.7).</summary>
    [Test]
    public void HostedChannelHelperFormatsNameAndPrioritizesModerator()
    {
        Assert.That(DiscordHostedChannelHelper.BuildChannelName(GuildChatScope.Guild, "Knights Of MU!"), Is.EqualTo("guild-knights-of-mu"));
        Assert.That(DiscordHostedChannelHelper.BuildChannelName(GuildChatScope.Alliance, "A+B"), Is.EqualTo("alliance-a-b"));

        var (accepted, notFitting) = DiscordHostedChannelHelper.PlanMemberAdditions(
            nonUserAndBotOverwriteCount: 2,
            remainingCurrentMemberCount: 496,
            missingLinkedMembers: [(30UL, false), (20UL, true), (10UL, false)]);

        Assert.That(accepted, Is.EqualTo(new[] { (20UL, true), (10UL, false) }));
        Assert.That(notFitting, Is.EqualTo(new[] { 30UL }));
    }

    /// <summary>Verifies <see cref="DiscordWebhookClient"/> retry, rate-limit, and <c>PostOnceAsync</c> mapping (§2.6, §5.4).</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task WebhookClientHandlesRateLimitRetriesAndTestOutcomes()
    {
        var delays = new List<TimeSpan>();
        var attempts = 0;
        var handler = new StubHandler(_ =>
        {
            attempts++;
            return attempts switch
            {
                1 => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("""{"retry_after":0.25}""", Encoding.UTF8, "application/json"),
                },
                2 => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                _ => new HttpResponseMessage(HttpStatusCode.NoContent)
                {
                    Headers = { { "X-RateLimit-Remaining", "0" }, { "X-RateLimit-Reset-After", "0.5" } },
                },
            };
        });

        using var http = new HttpClient(handler);
        var client = new DiscordWebhookClient(http, (d, _) =>
        {
            delays.Add(d);
            return Task.CompletedTask;
        });

        var embed = new DiscordEmbedPayload("Title", "Desc", 0x3498DB, DateTime.UtcNow);
        var ok = await client.SendWithRetryAsync("https://discord.com/api/webhooks/1/tok", [embed]).ConfigureAwait(false);
        Assert.That(ok, Is.True);
        Assert.That(attempts, Is.EqualTo(3));
        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(0.25), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(0.5) }));

        var badHost = await client.PostOnceAsync("https://evil.example/api/webhooks/1/tok", [embed]).ConfigureAwait(false);
        Assert.That(badHost, Is.EqualTo(DiscordTestOutcome.WebhookInvalid));
    }

    /// <summary>Verifies <see cref="PendingRoleRevocationQueue"/> handles re-links, DB errors, and removals (§4.3).</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task PendingRoleRevocationQueueHandlesRelinkAndDbError()
    {
        var queue = new PendingRoleRevocationQueue();
        queue.Add(1UL, 100UL, "Linked Player");
        queue.Add(2UL, 100UL, "Linked Player");
        queue.Add(3UL, 100UL, "Linked Player");

        var removed = new List<ulong>();
        var any = await queue.ProcessAsync(
            (uid, _) => Task.FromResult<bool?>(uid switch { 1UL => true, 2UL => null, _ => false }),
            (uid, _, _, _) =>
            {
                removed.Add(uid);
                return Task.FromResult(true);
            }).ConfigureAwait(false);

        Assert.That(any, Is.True);
        Assert.That(removed, Is.EqualTo(new[] { 3UL }));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
