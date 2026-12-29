// <copyright file="DiscordSecurityRoutingAndQueueTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using HNMO.Discord;
using HNMO.Discord.Provisioning;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>Offline edge-case tests for webhook validation, redaction, routing, dedup, queues, and flood guard.</summary>
[TestFixture]
public sealed class DiscordSecurityRoutingAndQueueTests
{
    /// <summary>Rejects disallowed schemes, private/loopback/link-local/mapped addresses, lookalikes, and traversal paths.</summary>
    /// <param name="url">Candidate webhook URL.</param>
    /// <param name="expected">Expected validation result.</param>
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("not-a-url", false)]
    [TestCase("https://discord.com/api/webhooks/123456/token-value", true)]
    [TestCase("  HTTPS://DISCORD.COM/api/webhooks/123456/token-value  ", true)]
    [TestCase("https://discordapp.com/api/webhooks/123456/token-value", true)]
    [TestCase("https://ptb.discord.com/api/webhooks/123456/token-value", true)]
    [TestCase("https://canary.discord.com/api/webhooks/123456/token-value", true)]
    [TestCase("http://discord.com/api/webhooks/123456/token-value", false)]
    [TestCase("ftp://discord.com/api/webhooks/123456/token-value", false)]
    [TestCase("file:///etc/passwd", false)]
    [TestCase("https://127.0.0.1/api/webhooks/123/tok", false)]
    [TestCase("https://[::1]/api/webhooks/123/tok", false)]
    [TestCase("https://[::ffff:127.0.0.1]/api/webhooks/123/tok", false)]
    [TestCase("https://[::ffff:10.0.0.1]/api/webhooks/123/tok", false)]
    [TestCase("https://10.0.0.1/api/webhooks/123/tok", false)]
    [TestCase("https://172.16.0.1/api/webhooks/123/tok", false)]
    [TestCase("https://192.168.1.1/api/webhooks/123/tok", false)]
    [TestCase("https://169.254.169.254/latest/meta-data/", false)]
    [TestCase("https://localhost/api/webhooks/123/tok", false)]
    [TestCase("https://discord.com.evil.example/api/webhooks/123/tok", false)]
    [TestCase("https://evil-discord.com/api/webhooks/123/tok", false)]
    [TestCase("https://discord.com@evil.example/api/webhooks/123/tok", false)]
    [TestCase("https://discord.com/api/webhooks/../users/@me", false)]
    [TestCase("https://discord.com/api/webhook/123/tok", false)]
    [TestCase("https://discord.com/api/webhooks/", false)]
    [TestCase("https://discord.com/api/webhooks/123", false)]
    [TestCase("https://discord.com/api/webhooks/123/", false)]
    [TestCase("https://discord.com/api/webhooks/abc/tok", false)]
    [TestCase("https://discord.com/api/webhooks/123/tok/", false)]
    [TestCase("https://discord.com/api/webhooks/123/tok/extra", false)]
    [TestCase("https://discord.com/api/webhooks/123456789/valid-token_abc-123", true)]
    public void WebhookValidatorEnforcesAllowlist(string? url, bool expected)
        => Assert.That(DiscordWebhookValidator.IsValidWebhookUrl(url), Is.EqualTo(expected), url);

    /// <summary>Verifies redaction handles null, empty, repeated, and whitespace secret entries.</summary>
    [Test]
    public void RedactSecretsHandlesEdgeInputsAndRepeatedOccurrences()
    {
        Assert.That(DiscordWebhookValidator.RedactSecrets(null, ["tok"]), Is.EqualTo(string.Empty));
        Assert.That(DiscordWebhookValidator.RedactSecrets(string.Empty, ["tok"]), Is.EqualTo(string.Empty));
        Assert.That(DiscordWebhookValidator.RedactSecrets("plain text", null), Is.EqualTo("plain text"));
        Assert.That(DiscordWebhookValidator.RedactSecrets("plain text", [null, "", "   "]), Is.EqualTo("plain text"));

        var text = "url=https://discord.com/api/webhooks/1/abc token=xyz.123 repeat=xyz.123 partial=xyz.12";
        var redacted = DiscordWebhookValidator.RedactSecrets(
            text,
            [null, "  ", "https://discord.com/api/webhooks/1/abc", "xyz.123"]);
        Assert.That(redacted, Is.EqualTo("url=[REDACTED] token=[REDACTED] repeat=[REDACTED] partial=xyz.12"));
    }

    /// <summary>Verifies <see cref="DiscordChannelRouting"/> fallback when bot is disabled, missing channels, and whitespace webhooks.</summary>
    [Test]
    public void ChannelRoutingHandlesBotDisabledWhitespaceWebhooksAndRealmMetadata()
    {
        var layout = DiscordServerLayout.LoadDefault();
        var botSettings = new DiscordBotSettings();
        var emptyRouting = DiscordChannelRouting.Build(layout, new Dictionary<string, ulong>(), botSettings);
        Assert.That(emptyRouting.StatusChannelId, Is.Null);
        Assert.That(emptyRouting.WorldChatChannelId, Is.Null);
        Assert.That(emptyRouting.GetChannelId(DiscordChannelCategory.Events), Is.Null);

        var discovered = new Dictionary<string, ulong> { ["events"] = 111, ["world-chat"] = 222, ["server-status"] = 333 };
        var routing = DiscordChannelRouting.Build(layout, discovered, botSettings);
        Assert.That(routing.StatusChannelId, Is.EqualTo(333UL));
        Assert.That(routing.WorldChatChannelId, Is.EqualTo(222UL));

        var settings = new DiscordSettings
        {
            UseBot = false,
            Webhooks =
            {
                [DiscordChannelCategory.Events] = "https://discord.com/api/webhooks/1/a",
                [DiscordChannelCategory.WorldNews] = "   ",
            },
        };

        // UseBot=false skips bot channel and falls back to webhook when configured.
        Assert.That(
            DiscordChannelRouting.ResolveDeliveryRoute(settings, routing, isBotReady: true, DiscordChannelCategory.Events),
            Is.EqualTo(((ulong?)null, "https://discord.com/api/webhooks/1/a")));
        Assert.That(
            DiscordChannelRouting.ResolveDeliveryRoute(settings, routing, isBotReady: true, DiscordChannelCategory.WorldNews),
            Is.EqualTo(((ulong?)null, (string?)null)));

        // Realm context normalizes casing and whitespace.
        var realm = new DiscordRealmContext("  CLASSIC ");
        Assert.That(realm.BindingProvider, Is.EqualTo("discord:classic"));
        Assert.That(realm.FormatStatusTitle("Status"), Is.EqualTo("Status [Classic]"));
    }

    /// <summary>Verifies <see cref="DiscordEventDeduplicator"/> isolates server/type and floors minute buckets accurately.</summary>
    [Test]
    public void EventDeduplicatorIsolatesKeysAndRespectsExactHourBoundary()
    {
        var dedup = new DiscordEventDeduplicator();
        var enter = new DateTime(2026, 12, 28, 12, 5, 0, DateTimeKind.Utc);
        var t0 = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter, t0), Is.True);
        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter.AddSeconds(59), t0), Is.False);
        Assert.That(dedup.TryMarkAnnounced(1, "BloodCastle", enter, t0), Is.True);
        Assert.That(dedup.TryMarkAnnounced(0, "DevilSquare", enter, t0), Is.True);
        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter.AddMinutes(1), t0), Is.True);

        // Exactly 1 hour elapsed is still retained ('> Retention' expires).
        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter, t0.AddHours(1)), Is.False);
        Assert.That(dedup.TryMarkAnnounced(0, "BloodCastle", enter, t0.AddHours(1).AddTicks(1)), Is.True);
    }

    /// <summary>Verifies <see cref="DiscordMessageQueue"/> clamps capacity, drops oldest under backpressure, batches by size, and rejects after dispose.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MessageQueueDropsOldestBatchesAndRejectsAfterDispose()
    {
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batches = new List<string[]>();
        var logger = new RecordingLogger();

        var queue = new DiscordMessageQueue(
            capacity: 2,
            async (batch, _) =>
            {
                lock (batches)
                {
                    batches.Add(batch.Select(e => e.Title).ToArray());
                }

                if (batch[0].Title == "m1")
                {
                    firstEntered.TrySetResult();
                    await releaseFirst.Task.ConfigureAwait(false);
                }
            },
            logger);

        Assert.That(queue.Enqueue(new DiscordEmbedPayload("m1", "d", 0, DateTime.UtcNow)), Is.True);
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        // Overflow capacity=2 while worker is paused on m1; oldest queued (m2) should drop.
        Assert.That(queue.Enqueue(new DiscordEmbedPayload("m2", "d", 0, DateTime.UtcNow)), Is.True);
        Assert.That(queue.Enqueue(new DiscordEmbedPayload("m3", "d", 0, DateTime.UtcNow)), Is.True);
        Assert.That(queue.Enqueue(new DiscordEmbedPayload("m4", "d", 0, DateTime.UtcNow)), Is.True);

        releaseFirst.TrySetResult();
        await queue.DisposeAsync().ConfigureAwait(false);

        Assert.That(queue.Enqueue(new DiscordEmbedPayload("after", "d", 0, DateTime.UtcNow)), Is.False);
        Assert.Throws<ArgumentNullException>(() => queue.Enqueue(null!));

        lock (batches)
        {
            var seen = batches.SelectMany(x => x).ToList();
            Assert.That(seen, Does.Contain("m1").And.Contain("m3").And.Contain("m4"));
            Assert.That(seen, Does.Not.Contain("m2"));
        }

        Assert.That(logger.Warnings.Any(w => w.Contains("dropped oldest", StringComparison.OrdinalIgnoreCase)), Is.True);
    }

    /// <summary>Verifies <see cref="DiscordChatQueue"/> clamps single lines, splits at 2000 chars, and ignores empty/post-dispose input.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ChatQueueClampsBatchesAndIgnoresPostDisposeWrites()
    {
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new List<string>();
        var queue = new DiscordChatQueue((msg, _) =>
        {
            lock (sent)
            {
                sent.Add(msg);
                if (sent.Count == 2)
                {
                    allDone.TrySetResult();
                }
            }

            return Task.CompletedTask;
        });

        queue.Enqueue(string.Empty);
        queue.Enqueue(new string('x', 2500)); // Clamped to 2000.
        queue.Enqueue("next");

        await allDone.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await queue.DisposeAsync().ConfigureAwait(false);
        queue.Enqueue("ignored-after-dispose");

        lock (sent)
        {
            Assert.That(sent, Has.Count.EqualTo(2));
            Assert.That(sent[0].Length, Is.EqualTo(DiscordChatQueue.MaxMessageLength));
            Assert.That(sent[1], Is.EqualTo("next"));
        }
    }

    /// <summary>Verifies <see cref="DiscordBackgroundQueue"/> isolates failing work items, rejects when full, and stops cleanly.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task BackgroundQueueIsolatesErrorsAndRejectsWhenFull()
    {
        var gateEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ranAfterError = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new RecordingLogger();

        var queue = new DiscordBackgroundQueue(logger);
        Assert.That(queue.TryEnqueue(async _ =>
        {
            gateEntered.TrySetResult();
            await releaseGate.Task.ConfigureAwait(false);
        }), Is.True);
        await gateEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        for (var i = 0; i < DiscordBackgroundQueue.Capacity; i++)
        {
            Assert.That(queue.TryEnqueue(_ => Task.CompletedTask), Is.True);
        }

        Assert.That(queue.TryEnqueue(_ => Task.CompletedTask), Is.False);
        Assert.That(logger.Warnings.Any(w => w.Contains("full or stopped", StringComparison.OrdinalIgnoreCase)), Is.True);

        releaseGate.TrySetResult();

        // Wait until worker drains enough to accept two more items (one throwing, one succeeding).
        SpinWait.SpinUntil(() => queue.TryEnqueue(_ => throw new InvalidOperationException("boom")), TimeSpan.FromSeconds(5));
        SpinWait.SpinUntil(
            () => queue.TryEnqueue(_ =>
            {
                ranAfterError.TrySetResult();
                return Task.CompletedTask;
            }),
            TimeSpan.FromSeconds(5));

        await ranAfterError.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await queue.DisposeAsync().ConfigureAwait(false);
        Assert.That(queue.TryEnqueue(_ => Task.CompletedTask), Is.False);
    }

    /// <summary>Verifies <see cref="DiscordFloodGuard"/> clamps limits, isolates users, recovers at 60s, and sweeps expired entries.</summary>
    [Test]
    public void FloodGuardHandlesLimitsRecoveryPerUserIsolationAndSweep()
    {
        var guard = new DiscordFloodGuard(0); // Clamped to 1.
        var t0 = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(guard.TryRegister(1UL, t0), Is.True);
        Assert.That(guard.TryRegister(1UL, t0.AddSeconds(59).AddMilliseconds(999)), Is.False);
        Assert.That(guard.TryRegister(2UL, t0.AddSeconds(1)), Is.True); // Isolated per user.
        Assert.That(guard.TryRegister(1UL, t0.AddSeconds(60)), Is.True); // Exact recovery boundary.

        guard.UpdateLimit(2);
        Assert.That(guard.TryRegister(1UL, t0.AddSeconds(61)), Is.True);
        Assert.That(guard.TryRegister(1UL, t0.AddSeconds(62)), Is.False);

        // Trigger the 100-call sweep path without losing active state.
        for (ulong i = 100; i < 210; i++)
        {
            Assert.That(guard.TryRegister(i, t0.AddMinutes(5)), Is.True);
        }
    }

    /// <summary>Verifies <see cref="DiscordWebhookClient"/> retry exhaustion, non-retryable statuses, Retry-After delta, and redaction.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WebhookClientHandlesExhaustionNonRetryableStatusesAndHeaderFallback()
    {
        var embed = new DiscordEmbedPayload(new string('T', 400), new string('D', 5000), 0x123456, DateTime.UtcNow, new string('F', 3000));
        var json = DiscordWebhookClient.SerializePayload([embed]);
        Assert.That(json, Does.Contain("\"allowed_mentions\":{\"parse\":[]}"));
        using var doc = JsonDocument.Parse(json);
        var serializedEmbed = doc.RootElement.GetProperty("embeds")[0];
        Assert.That(serializedEmbed.GetProperty("title").GetString()!.Length, Is.EqualTo(DiscordFormatting.MaxTitleLength));
        Assert.That(serializedEmbed.GetProperty("description").GetString()!.Length, Is.EqualTo(DiscordFormatting.MaxDescriptionLength));
        var footerLength = serializedEmbed.GetProperty("footer").GetProperty("text").GetString()!.Length;
        Assert.That(footerLength, Is.EqualTo(DiscordEmbedPayload.MaxTotalTextLength - DiscordFormatting.MaxTitleLength - DiscordFormatting.MaxDescriptionLength));
        Assert.That(serializedEmbed.GetProperty("title").GetString()!.Length + serializedEmbed.GetProperty("description").GetString()!.Length + footerLength, Is.LessThanOrEqualTo(DiscordEmbedPayload.MaxTotalTextLength));

        // 400 / 401 / 403 / 404 do not retry.
        var calls = 0;
        var logger = new RecordingLogger();
        using (var http = new HttpClient(new StubHandler(_ =>
               {
                   calls++;
                   return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("bad https://discord.com/api/webhooks/1/secret") };
               })))
        {
            var client = new DiscordWebhookClient(http, (_, _) => Task.CompletedTask, logger);
            Assert.That(await client.SendWithRetryAsync("https://discord.com/api/webhooks/1/secret", [embed]).ConfigureAwait(false), Is.False);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(logger.Warnings.Single(), Does.Contain("[REDACTED]").And.Not.Contain("secret"));
        }

        // 429 without JSON body uses Retry-After delta header and stops after 5 attempts.
        var attempts = 0;
        var delays = new List<TimeSpan>();
        using (var http = new HttpClient(new StubHandler(_ =>
               {
                   attempts++;
                   var msg = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                   msg.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1.5));
                   return msg;
               })))
        {
            var client = new DiscordWebhookClient(http, (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });
            Assert.That(await client.SendWithRetryAsync("https://discord.com/api/webhooks/1/secret", [embed]).ConfigureAwait(false), Is.False);
            Assert.That(attempts, Is.EqualTo(DiscordWebhookClient.MaximumAttempts));
            Assert.That(delays, Is.EqualTo(Enumerable.Repeat(TimeSpan.FromSeconds(1.5), 4)));
        }

        // PostOnceAsync maps 401/403/404 -> WebhookInvalid, 500 & HttpRequestException -> Failed, 204 -> SentByWebhook.
        foreach (var (status, expected) in new[]
                 {
                     (HttpStatusCode.NoContent, DiscordTestOutcome.SentByWebhook),
                     (HttpStatusCode.Unauthorized, DiscordTestOutcome.WebhookInvalid),
                     (HttpStatusCode.Forbidden, DiscordTestOutcome.WebhookInvalid),
                     (HttpStatusCode.NotFound, DiscordTestOutcome.WebhookInvalid),
                     (HttpStatusCode.InternalServerError, DiscordTestOutcome.Failed),
                 })
        {
            using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(status)));
            var client = new DiscordWebhookClient(http);
            Assert.That(await client.PostOnceAsync("https://discord.com/api/webhooks/1/secret", [embed]).ConfigureAwait(false), Is.EqualTo(expected));
        }

        var errorLogger = new RecordingLogger();
        using (var failingHttp = new HttpClient(new ThrowingHandler(() => new HttpRequestException("boom https://discord.com/api/webhooks/1/secret"))))
        {
            var client = new DiscordWebhookClient(failingHttp, logger: errorLogger);
            Assert.That(await client.PostOnceAsync("https://discord.com/api/webhooks/1/secret", [embed]).ConfigureAwait(false), Is.EqualTo(DiscordTestOutcome.Failed));
            Assert.That(errorLogger.Warnings.Single(), Does.Contain("[REDACTED]").And.Not.Contain("secret"));
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class ThrowingHandler(Func<Exception> factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(factory());
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                lock (this.Warnings)
                {
                    this.Warnings.Add(formatter(state, exception));
                }
            }
        }
    }
}
