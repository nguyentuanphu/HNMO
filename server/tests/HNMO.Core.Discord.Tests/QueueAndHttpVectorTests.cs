// <copyright file="QueueAndHttpVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Verifies all 18 vectors in <c>queue-and-http.json</c> plus real loopback <see cref="FakeDiscordHttpServer"/> contract tests,
/// OQ-15 (no trailing 32s sleep), and OQ-16 (429 counts toward 5 attempts).
/// </summary>
[TestFixture]
public sealed class QueueAndHttpVectorTests
{
    /// <summary>Verifies exact webhook JSON payload serialization with empty <c>allowed_mentions.parse</c>.</summary>
    [Test]
    public void WebhookPayloadSampleMatchesSpec()
    {
        using var doc = TestSupport.LoadVector("queue-and-http.json");
        var expected = doc.RootElement.GetProperty("webhookPayloadSample").GetRawText();

        DiscordEmbed[] embeds =
        [
            new("@everyone hello", "desc", DiscordMarkdown.EventColor, TestSupport.FixedUtc, "Server: Test"),
            new("no-footer", "desc2", DiscordMarkdown.BossKillColor, TestSupport.FixedUtc, Footer: null),
        ];

        var actualJson = DiscordWebhookClient.SerializePayload(embeds);
        using var actualDoc = JsonDocument.Parse(actualJson);
        using var expectedDoc = JsonDocument.Parse(expected);
        Assert.That(JsonElement.DeepEquals(actualDoc.RootElement, expectedDoc.RootElement), Is.True, actualJson);
    }

    /// <summary>Executes all 8 HTTP retry matrix vectors against a real loopback <see cref="FakeDiscordHttpServer"/>.</summary>
    [Test]
    public async Task HttpRetryMatrixVectorsMatchSpecAsync()
    {
        using var doc = TestSupport.LoadVector("queue-and-http.json");
        var vectors = doc.RootElement.GetProperty("httpRetryMatrix");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(8));

        DiscordEmbed[] batch = [new("title", "desc", DiscordMarkdown.EventColor, TestSupport.FixedUtc)];

        foreach (var item in vectors.EnumerateArray())
        {
            var caseName = item.GetProperty("caseName").GetString()!;
            var expectedAttempts = item.GetProperty("attemptCount").GetInt32();

            using var server = new FakeDiscordHttpServer();
            switch (caseName)
            {
                case "204-ok":
                    server.EnqueueResponse(new FakeDiscordResponse(204));
                    break;
                case "429-body-retry-then-204":
                    server.EnqueueResponse(new FakeDiscordResponse(429, """{"retry_after":0.01}"""));
                    server.EnqueueResponse(new FakeDiscordResponse(204));
                    break;
                case "400-no-retry":
                    server.EnqueueResponse(new FakeDiscordResponse(400, """{"message":"bad"}"""));
                    break;
                case "401-no-retry":
                    server.EnqueueResponse(new FakeDiscordResponse(401));
                    break;
                case "403-no-retry":
                    server.EnqueueResponse(new FakeDiscordResponse(403));
                    break;
                case "404-no-retry":
                    server.EnqueueResponse(new FakeDiscordResponse(404));
                    break;
                case "500-retry-then-204":
                    server.EnqueueResponse(new FakeDiscordResponse(500));
                    server.EnqueueResponse(new FakeDiscordResponse(204));
                    break;
                case "500-exhaust-5-attempts":
                    for (var i = 0; i < 6; i++)
                    {
                        server.EnqueueResponse(new FakeDiscordResponse(500));
                    }

                    break;
            }

            var recordedDelays = new List<TimeSpan>();
            using var httpClient = server.CreateClient();
            using var client = new DiscordWebhookClient(httpClient, (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

            var attempts = await client.SendBatchAsync(TestSupport.FakeWebhookUrl, batch).ConfigureAwait(false);
            Assert.That(attempts, Is.EqualTo(expectedAttempts), caseName);
            Assert.That(server.Requests.Count, Is.EqualTo(expectedAttempts), caseName);
            Assert.That(server.Requests[0].Method, Is.EqualTo("POST"), caseName);
            Assert.That(server.Requests[0].ContentType, Does.StartWith("application/json"), caseName);

            if (caseName == "500-exhaust-5-attempts")
            {
                // OQ-15 (CORE-MAY): 4 backoff delays (2s, 4s, 8s, 16s), NO trailing 32s sleep after attempt 5.
                Assert.That(recordedDelays, Is.EqualTo(new[]
                {
                    TimeSpan.FromSeconds(2),
                    TimeSpan.FromSeconds(4),
                    TimeSpan.FromSeconds(8),
                    TimeSpan.FromSeconds(16),
                }));
            }
        }
    }

    /// <summary>Verifies OQ-16 (429 counts toward 5 attempts), X-RateLimit-Remaining=0 wait, redirect rejection, and PostOnceAsync mapping.</summary>
    [Test]
    public async Task RateLimitRedirectAndTestOutcomeContractMatchesSpecAsync()
    {
        DiscordEmbed embed = new("t", "d", DiscordMarkdown.EventColor, TestSupport.FixedUtc);

        using (var server = new FakeDiscordHttpServer())
        {
            for (var i = 0; i < 6; i++)
            {
                server.EnqueueResponse(new FakeDiscordResponse(429, """{"retry_after":0.25}"""));
            }

            var delays = new List<TimeSpan>();
            using var http = server.CreateClient();
            using var client = new DiscordWebhookClient(http, (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

            var attempts = await client.SendBatchAsync(TestSupport.FakeWebhookUrl, [embed]).ConfigureAwait(false);
            Assert.That(attempts, Is.EqualTo(5));
            Assert.That(delays.Count, Is.EqualTo(4));
        }

        // X-RateLimit-Remaining == "0" waits Reset-After seconds.
        using (var server = new FakeDiscordHttpServer())
        {
            server.EnqueueResponse(new FakeDiscordResponse(204, Headers: new Dictionary<string, string>
            {
                ["X-RateLimit-Remaining"] = "0",
                ["X-RateLimit-Reset-After"] = "1.5",
            }));

            var delays = new List<TimeSpan>();
            using var http = server.CreateClient();
            using var client = new DiscordWebhookClient(http, (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

            await client.SendBatchAsync(TestSupport.FakeWebhookUrl, [embed]).ConfigureAwait(false);
            Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(1.5) }));
        }

        // Redirect (302) is NOT followed (AllowAutoRedirect = false) and yields Failed on test call.
        using (var server = new FakeDiscordHttpServer())
        {
            server.EnqueueResponse(new FakeDiscordResponse(302, Headers: new Dictionary<string, string> { ["Location"] = "https://example.test/evil" }));
            using var http = server.CreateClient();
            using var client = new DiscordWebhookClient(http);
            var outcome = await client.PostOnceAsync(TestSupport.FakeWebhookUrl, embed).ConfigureAwait(false);
            Assert.That(outcome.Outcome, Is.EqualTo(DiscordTestOutcome.Failed));
            Assert.That(server.Requests.Count, Is.EqualTo(1));
        }

        // 401/403/404 map to WebhookInvalid; 204 maps to SentByWebhook.
        using (var server = new FakeDiscordHttpServer())
        {
            server.EnqueueResponse(new FakeDiscordResponse(204));
            server.EnqueueResponse(new FakeDiscordResponse(401));
            server.EnqueueResponse(new FakeDiscordResponse(403));
            server.EnqueueResponse(new FakeDiscordResponse(404));
            using var http = server.CreateClient();
            using var client = new DiscordWebhookClient(http);
            Assert.That((await client.PostOnceAsync(TestSupport.FakeWebhookUrl, embed).ConfigureAwait(false)).Outcome, Is.EqualTo(DiscordTestOutcome.SentByWebhook));
            Assert.That((await client.PostOnceAsync(TestSupport.FakeWebhookUrl, embed).ConfigureAwait(false)).Outcome, Is.EqualTo(DiscordTestOutcome.WebhookInvalid));
            Assert.That((await client.PostOnceAsync(TestSupport.FakeWebhookUrl, embed).ConfigureAwait(false)).Outcome, Is.EqualTo(DiscordTestOutcome.WebhookInvalid));
            Assert.That((await client.PostOnceAsync(TestSupport.FakeWebhookUrl, embed).ConfigureAwait(false)).Outcome, Is.EqualTo(DiscordTestOutcome.WebhookInvalid));
        }
    }

    /// <summary>Executes the drop-oldest queue overflow vector (capacity 2).</summary>
    [Test]
    public async Task QueueOverflowCapacity2VectorMatchesSpecAsync()
    {
        using var doc = TestSupport.LoadVector("queue-and-http.json");
        var expected = doc.RootElement.GetProperty("queueOverflowCapacity2");

        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batches = new List<string[]>();

        var queue = new DiscordMessageQueue(2, async (batch, _) =>
        {
            batches.Add(batch.Select(static e => e.Title).ToArray());
            if (batches.Count == 1)
            {
                firstEntered.SetResult();
                await releaseFirst.Task.ConfigureAwait(false);
            }
        });

        Assert.That(queue.Enqueue(new DiscordEmbed("1", "d", 0, TestSupport.FixedUtc)), Is.True);
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        queue.Enqueue(new DiscordEmbed("2", "d", 0, TestSupport.FixedUtc));
        queue.Enqueue(new DiscordEmbed("3", "d", 0, TestSupport.FixedUtc));
        queue.Enqueue(new DiscordEmbed("4", "d", 0, TestSupport.FixedUtc));
        releaseFirst.SetResult();
        await queue.DisposeAsync().ConfigureAwait(false);

        Assert.That(queue.Enqueue(new DiscordEmbed("after", "d", 0, TestSupport.FixedUtc)), Is.False);
        Assert.That(batches.Count, Is.EqualTo(expected.GetArrayLength()));
        for (var i = 0; i < batches.Count; i++)
        {
            Assert.That(batches[i], Is.EqualTo(expected[i].EnumerateArray().Select(static x => x.GetString()).ToArray()));
        }
    }

    /// <summary>Executes the 6000-character embed batch split vector.</summary>
    [Test]
    public async Task EmbedBatchSplitAt6000VectorMatchesSpecAsync()
    {
        using var doc = TestSupport.LoadVector("queue-and-http.json");
        var expected = doc.RootElement.GetProperty("embedBatchSplitAt6000");

        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batches = new List<(string Title, int DescLen)[]>();

        var queue = new DiscordMessageQueue(10, async (batch, _) =>
        {
            batches.Add(batch.Select(static e => (e.Title, e.Description.Length)).ToArray());
            if (batches.Count == 1)
            {
                firstEntered.SetResult();
                await releaseFirst.Task.ConfigureAwait(false);
            }
        });

        queue.Enqueue(new DiscordEmbed("1", "a", 0, TestSupport.FixedUtc));
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        queue.Enqueue(new DiscordEmbed("2", new string('b', 4096), 0, TestSupport.FixedUtc));
        queue.Enqueue(new DiscordEmbed("3", new string('c', 4096), 0, TestSupport.FixedUtc));
        releaseFirst.SetResult();
        await queue.DisposeAsync().ConfigureAwait(false);

        Assert.That(batches.Count, Is.EqualTo(expected.GetArrayLength()));
        for (var i = 0; i < batches.Count; i++)
        {
            var e = expected[i][0];
            Assert.That(batches[i][0].Title, Is.EqualTo(e.GetProperty("title").GetString()));
            Assert.That(batches[i][0].DescLen, Is.EqualTo(e.GetProperty("descLen").GetInt32()));
        }
    }

    /// <summary>Executes the chat queue batching and 2000-char truncation vector.</summary>
    [Test]
    public async Task ChatQueueBatchingAndTruncationVectorMatchesSpecAsync()
    {
        using var doc = TestSupport.LoadVector("queue-and-http.json");
        var expected = doc.RootElement.GetProperty("chatQueueBatchingAndTruncation");

        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new List<string>();
        var allSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var queue = new DiscordChatQueue(async (text, _) =>
        {
            sent.Add(text);
            if (sent.Count == 1)
            {
                firstEntered.SetResult();
                await releaseFirst.Task.ConfigureAwait(false);
            }
            else if (sent.Count == 3)
            {
                allSent.SetResult();
            }
        });

        queue.Enqueue("first");
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        queue.Enqueue("second");
        queue.Enqueue("third");
        queue.Enqueue(new string('z', 2500));
        releaseFirst.SetResult();
        await allSent.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await queue.DisposeAsync().ConfigureAwait(false);

        Assert.That(sent.Count, Is.EqualTo(3));
        Assert.That(sent[0].Length, Is.EqualTo(expected[0].GetProperty("length").GetInt32()));
        Assert.That(sent[0], Is.EqualTo(expected[0].GetProperty("preview").GetString()));
        Assert.That(sent[1].Length, Is.EqualTo(expected[1].GetProperty("length").GetInt32()));
        Assert.That(sent[1], Is.EqualTo(expected[1].GetProperty("preview").GetString()));
        Assert.That(sent[2].Length, Is.EqualTo(expected[2].GetProperty("length").GetInt32()));
        Assert.That(sent[2], Is.EqualTo(new string('z', 2000)));
    }

    /// <summary>Executes the pending role revocations vector scenario.</summary>
    [Test]
    public async Task PendingRoleRevocationsVectorMatchesSpecAsync()
    {
        using var doc = TestSupport.LoadVector("queue-and-http.json");
        var expected = doc.RootElement.GetProperty("pendingRoleRevocations");

        var revocations = new DiscordPendingRoleRevocations();
        revocations.Add(new DiscordPendingRoleRevocation(1UL, 100UL, "Linked Player"));
        revocations.Add(new DiscordPendingRoleRevocation(1UL, 100UL, "Linked Player"));
        revocations.Add(new DiscordPendingRoleRevocation(2UL, 100UL, "Linked Player"));
        Assert.That(revocations.Count, Is.EqualTo(expected.GetProperty("countAfterDuplicateAdd").GetInt32()));

        var revokedUnknown = await revocations.ProcessAsync(
            (_, _) => ValueTask.FromResult<bool?>(null),
            _ => true,
            (_, _) => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.That(revokedUnknown, Is.EqualTo(expected.GetProperty("revokedWhenDbUnknown").GetInt32()));
        Assert.That(revocations.Count, Is.EqualTo(expected.GetProperty("countAfterDbUnknown").GetInt32()));

        await revocations.ProcessAsync(
            (uid, _) => ValueTask.FromResult<bool?>(uid == 1UL ? true : null),
            _ => true,
            (_, _) => ValueTask.FromResult(true)).ConfigureAwait(false);

        var remaining = revocations.Snapshot();
        var expectedRemaining = expected.GetProperty("remainingAfterRelinkUser1");
        Assert.That(remaining.Count, Is.EqualTo(expectedRemaining.GetArrayLength()));
        Assert.That(remaining[0].UserId, Is.EqualTo(expectedRemaining[0].GetProperty("UserId").GetUInt64()));
        Assert.That(remaining[0].GuildId, Is.EqualTo(expectedRemaining[0].GetProperty("GuildId").GetUInt64()));
        Assert.That(remaining[0].RoleName, Is.EqualTo(expectedRemaining[0].GetProperty("RoleName").GetString()));
    }

    /// <summary>Verifies circular chat ring drop-oldest at capacity 100, post-dispose no-op, and single oversized 6400-char embed delivery.</summary>
    [Test]
    public async Task DecoupledQueueRingOverflowAndSingleOversizedEmbedMatchSpecAsync()
    {
        // 1. DiscordChatQueue: 100-slot ring drops oldest while 1st send is in-flight, and post-dispose Enqueue is silent no-op.
        var firstBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unblockFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var chatDelivered = new List<string>();
        var secondDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var chatQueue = new DiscordChatQueue(async (payload, _) =>
        {
            chatDelivered.Add(payload);
            if (chatDelivered.Count == 1)
            {
                firstBlocked.SetResult();
                await unblockFirst.Task.ConfigureAwait(false);
            }
            else
            {
                secondDelivered.SetResult();
            }
        });

        chatQueue.Enqueue("in-flight");
        await firstBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        for (var i = 1; i <= 105; i++)
        {
            chatQueue.Enqueue($"line-{i:D3}");
        }

        unblockFirst.SetResult();
        await secondDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await chatQueue.DisposeAsync().ConfigureAwait(false);
        chatQueue.Enqueue("ignored-after-dispose");

        var allLinesAfterFirst = string.Join('\n', chatDelivered.Skip(1)).Split('\n');
        Assert.That(allLinesAfterFirst[0], Is.EqualTo("line-006"));
        Assert.That(allLinesAfterFirst, Does.Not.Contain("ignored-after-dispose"));

        // 2. DiscordMessageQueue: single embed with 6400 total text length (> 6000 batch limit) is sent alone without stalling,
        // and capacity <= 0 clamps cleanly to 1.
        var clampedQueue = new DiscordMessageQueue(0, (_, _) => ValueTask.CompletedTask);
        Assert.That(clampedQueue.Enqueue(new DiscordEmbed("clamp-ok", "d", 0, TestSupport.FixedUtc)), Is.True);
        await clampedQueue.DisposeAsync().ConfigureAwait(false);

        var embedBatches = new List<IReadOnlyList<DiscordEmbed>>();
        var msgQueue = new DiscordMessageQueue(5, (batch, _) =>
        {
            embedBatches.Add(batch);
            return ValueTask.CompletedTask;
        });

        var hugeEmbed = new DiscordEmbed(
            new string('T', 256),
            new string('D', 4096),
            DiscordMarkdown.EventColor,
            TestSupport.FixedUtc,
            new string('F', 2048));
        Assert.That(hugeEmbed.TextLength, Is.EqualTo(6400));
        Assert.That(msgQueue.Enqueue(hugeEmbed), Is.True);
        Assert.That(msgQueue.Enqueue(new DiscordEmbed("after-huge", "ok", 0, TestSupport.FixedUtc)), Is.True);
        await msgQueue.DisposeAsync().ConfigureAwait(false);

        Assert.That(embedBatches.Count, Is.EqualTo(2));
        Assert.That(embedBatches[0].Single().TextLength, Is.EqualTo(6400));
        Assert.That(embedBatches[1].Single().Title, Is.EqualTo("after-huge"));
    }
}
