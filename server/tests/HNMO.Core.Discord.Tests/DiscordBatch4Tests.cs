// <copyright file="DiscordBatch4Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using HNMO.Discord;
using NUnit.Framework;

/// <summary>Unit tests for <see cref="HNMO.Discord"/> Batch 4 (slash commands, GM dual gate, rank cache, inbound chat pipeline, scheduled events).</summary>
[TestFixture]
public sealed class DiscordBatch4Tests
{
    /// <summary>Verifies all 15 slash commands, GM dual gate, announcement bounds, and 2-min rank cache (§2.8, §5.10, §5.11).</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task SlashCommandsGmGateAndRankCacheWork()
    {
        var defs = DiscordSlashCommands.BuildDefinitions();
        Assert.That(defs, Has.Count.EqualTo(15));
        Assert.That(DiscordSlashCommands.IsAuthorizedGameMaster(true, true, true), Is.True);
        Assert.That(DiscordSlashCommands.IsAuthorizedGameMaster(false, true, true), Is.False);
        Assert.That(DiscordSlashCommands.IsAuthorizedGameMaster(true, false, true), Is.False);
        Assert.That(DiscordSlashCommands.IsAuthorizedGameMaster(true, true, false), Is.False);

        Assert.That(DiscordSlashCommands.TryValidateAnnouncement("  hi  ", out var trimmed), Is.True);
        Assert.That(trimmed, Is.EqualTo("hi"));
        Assert.That(DiscordSlashCommands.TryValidateAnnouncement(new string('a', 201), out _), Is.False);
        Assert.That(DiscordSlashCommands.GetStatusColor(true), Is.EqualTo(DiscordColors.SuccessGreen));
        Assert.That(DiscordSlashCommands.GetStatusColor(false), Is.EqualTo(DiscordColors.DangerRed));

        var cmd = new DiscordSlashCommands();
        var calls = 0;
        var t0 = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var first = await cmd.GetRankingAsync(10, t0, (_, _) =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<(string, int, int)>>([("Hero", 400, 5)]);
        }).ConfigureAwait(false);
        var second = await cmd.GetRankingAsync(10, t0.AddSeconds(30), (_, _) =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<(string, int, int)>>([]);
        }).ConfigureAwait(false);
        var third = await cmd.GetRankingAsync(10, t0.AddMinutes(2), (_, _) =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<(string, int, int)>>([("Hero", 400, 6)]);
        }).ConfigureAwait(false);

        Assert.That(calls, Is.EqualTo(2));
        Assert.That(first[0].Resets, Is.EqualTo(5));
        Assert.That(second[0].Resets, Is.EqualTo(5));
        Assert.That(third[0].Resets, Is.EqualTo(6));
    }

    /// <summary>Verifies <see cref="DiscordInboundChatPipeline"/> binding mode checks and 10-step ordering (§5.8).</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task InboundChatPipelineEnforcesBindingModesAndOrdering()
    {
        var bridge = new DiscordChatBridgeSettings
        {
            BindingMode = DiscordGuildChatBindingMode.GuildOwnedOnly,
            AllowedDiscordServerIds = [100UL],
            MaximumMessagesPerMinute = 1,
        };

        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(bridge, true, 100UL), Is.EqualTo(DiscordChatBindResult.ModeNotAllowed));
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(bridge, false, 200UL), Is.EqualTo(DiscordChatBindResult.ServerNotAllowed));
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(bridge, false, 100UL), Is.EqualTo(DiscordChatBindResult.Success));

        var guard = new DiscordFloodGuard(1);
        var now = DateTime.UtcNow;
        var dbCalls = 0;

        var res1 = await DiscordInboundChatPipeline.ProcessAsync(
            true,
            guard,
            1UL,
            now,
            bridge,
            "hello",
            _ =>
            {
                dbCalls++;
                return Task.FromResult((true, true, (DateTime?)null, true));
            },
            _ => true,
            _ => Task.FromResult(true)).ConfigureAwait(false);
        Assert.That(res1, Is.EqualTo(DiscordChatPostResult.Sent));
        Assert.That(dbCalls, Is.EqualTo(1));

        var res2 = await DiscordInboundChatPipeline.ProcessAsync(
            true,
            guard,
            1UL,
            now.AddSeconds(5),
            bridge,
            "flood",
            _ =>
            {
                dbCalls++;
                return Task.FromResult((true, true, (DateTime?)null, true));
            },
            _ => true,
            _ => Task.FromResult(true)).ConfigureAwait(false);
        Assert.That(res2, Is.EqualTo(DiscordChatPostResult.TooFast));
        Assert.That(dbCalls, Is.EqualTo(1));
    }

    /// <summary>Verifies <see cref="DiscordScheduledEventSync.NormalizeWindow"/> (§6).</summary>
    [Test]
    public void ScheduledEventSyncNormalizesWindow()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(DiscordScheduledEventSync.NormalizeWindow(now.AddSeconds(30), null, now), Is.Null);

        var normalized = DiscordScheduledEventSync.NormalizeWindow(now.AddMinutes(10), null, now);
        Assert.That(normalized, Is.Not.Null);
        Assert.That(normalized!.Value.EndUtc - normalized.Value.StartUtc, Is.EqualTo(TimeSpan.FromHours(2)));
    }
}
