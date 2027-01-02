// <copyright file="Batch119DiscordLifecycleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using HNMO.Discord;
using NUnit.Framework;

/// <summary>Batch 119 Item 4 tests for chat bridge rate limiting, message length clamping, and status update interval fallback.</summary>
[TestFixture]
public sealed class Batch119DiscordLifecycleTests
{
    /// <summary>Verifies <see cref="DiscordChatBridgeSettings.MaximumMessagesPerMinute"/> throttling in <see cref="DiscordInboundChatPipeline.ProcessAsync"/> and window recovery without a live Discord gateway.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ChatBridgeMaximumMessagesPerMinuteThrottlesAndRecoversAfterWindow()
    {
        var settings = new DiscordChatBridgeSettings
        {
            MaximumMessagesPerMinute = 2,
        };
        var guard = new DiscordFloodGuard(settings.MaximumMessagesPerMinute);
        var t0 = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        var dbCalls = 0;
        var published = new List<string>();

        Task<(bool, bool, DateTime?, bool)> ResolveOk(ulong _)
        {
            dbCalls++;
            return Task.FromResult((true, true, (DateTime?)null, true));
        }

        Task<bool> Publish(string text)
        {
            published.Add(text);
            return Task.FromResult(true);
        }

        // First two messages within 60s are delivered.
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(true, guard, 1001UL, t0, settings, "first", ResolveOk, publishAsync: Publish).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.Sent));
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(true, guard, 1001UL, t0.AddSeconds(10), settings, "second", ResolveOk, publishAsync: Publish).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.Sent));

        // Third message before the 60s window expires is throttled before touching account lookup or publisher.
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(true, guard, 1001UL, t0.AddSeconds(59), settings, "third", ResolveOk, publishAsync: Publish).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.TooFast));

        // Another user has an independent bucket.
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(true, guard, 2002UL, t0.AddSeconds(59), settings, "other", ResolveOk, publishAsync: Publish).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.Sent));

        // Once the oldest message ages out at +60s, user 1001 can send again.
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(true, guard, 1001UL, t0.AddSeconds(60), settings, "fourth", ResolveOk, publishAsync: Publish).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.Sent));

        // Updating limit to <= 0 clamps to 1 message per minute.
        settings.MaximumMessagesPerMinute = 0;
        Assert.That(settings.MaximumMessagesPerMinute, Is.EqualTo(1));
        settings.MaximumMessagesPerMinute = -5;
        Assert.That(settings.MaximumMessagesPerMinute, Is.EqualTo(1));
        guard.UpdateLimit(0);
        Assert.That(guard.TryRegister(3003UL, t0), Is.True);
        Assert.That(guard.TryRegister(3003UL, t0.AddSeconds(1)), Is.False);

        Assert.Multiple(() =>
        {
            Assert.That(dbCalls, Is.EqualTo(4));
            Assert.That(published, Is.EqualTo(new[] { "first", "second", "other", "fourth" }));
        });
    }

    /// <summary>Verifies <see cref="DiscordChatBridgeSettings.MaximumMessageLength"/> clamps non-positive values to 1 and truncates inbound pipeline messages.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ChatBridgeMaximumMessageLengthClampsValuesAndTruncatesInboundText()
    {
        var settings = new DiscordChatBridgeSettings();
        Assert.Multiple(() =>
        {
            Assert.That(settings.MaximumMessageLength, Is.EqualTo(100));
            Assert.That(settings.MaximumMessagesPerMinute, Is.EqualTo(10));
        });

        settings.MaximumMessageLength = 0;
        Assert.That(settings.MaximumMessageLength, Is.EqualTo(1));

        settings.MaximumMessageLength = -42;
        Assert.That(settings.MaximumMessageLength, Is.EqualTo(1));

        settings.MaximumMessageLength = int.MinValue;
        Assert.That(settings.MaximumMessageLength, Is.EqualTo(1));

        var guard = new DiscordFloodGuard(10);
        var now = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        string? delivered = null;

        Task<(bool, bool, DateTime?, bool)> ResolveOk(ulong _)
            => Task.FromResult((true, true, (DateTime?)null, true));

        Task<bool> Capture(string text)
        {
            delivered = text;
            return Task.FromResult(true);
        }

        // Clamped length of 1 delivers a single character.
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(true, guard, 10UL, now, settings, "abcdef", ResolveOk, publishAsync: Capture).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.Sent));
        Assert.That(delivered, Is.EqualTo("a"));

        // Positive configured length truncates inbound text to exactly that length.
        settings.MaximumMessageLength = 10;
        Assert.That(settings.MaximumMessageLength, Is.EqualTo(10));
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(true, guard, 10UL, now, settings, "1234567890123456789012345", ResolveOk, publishAsync: Capture).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.Sent));
        Assert.That(delivered, Is.EqualTo("1234567890"));
    }

    /// <summary>Verifies <see cref="DiscordBotSettings.StatusUpdateInterval"/> falls back to 1 minute for zero and negative durations.</summary>
    [Test]
    public void StatusUpdateIntervalNonPositiveValuesFallBackToOneMinute()
    {
        var bot = new DiscordBotSettings();
        Assert.That(bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromMinutes(1)));

        bot.StatusUpdateInterval = TimeSpan.FromSeconds(15);
        Assert.That(bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromSeconds(15)));

        bot.StatusUpdateInterval = TimeSpan.Zero;
        Assert.That(bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromMinutes(1)));

        bot.StatusUpdateInterval = TimeSpan.FromSeconds(-1);
        Assert.That(bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromMinutes(1)));

        bot.StatusUpdateInterval = TimeSpan.FromMinutes(-5);
        Assert.That(bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromMinutes(1)));

        bot.StatusUpdateInterval = TimeSpan.MinValue;
        Assert.That(bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromMinutes(1)));

        bot.StatusUpdateInterval = TimeSpan.FromMinutes(5);
        Assert.That(bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromMinutes(5)));
    }
}
