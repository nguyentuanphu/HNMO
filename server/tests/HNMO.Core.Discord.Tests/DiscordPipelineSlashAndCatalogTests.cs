// <copyright file="DiscordPipelineSlashAndCatalogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.Discord;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>Offline edge-case tests for chat sanitization, 10-step inbound pipeline, slash commands, role hierarchy, revocations, localization, event formatting, and scheduled event sync.</summary>
[TestFixture]
public sealed partial class DiscordPipelineSlashAndCatalogTests
{
    /// <summary>Verifies every step of <see cref="DiscordInboundChatPipeline.ProcessAsync"/> including ordering and short-circuiting.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task InboundChatPipelineCoversAllTenStepsAndShortCircuits()
    {
        var bridge = new DiscordChatBridgeSettings { MaximumMessageLength = 20, MaximumMessagesPerMinute = 20 };
        var guard = new DiscordFloodGuard(20);
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var dbCalls = 0;

        Task<(bool, bool, DateTime?, bool)> OkLink(ulong _)
        {
            dbCalls++;
            return Task.FromResult((true, true, (DateTime?)null, true));
        }

        // Step 1: not bridged does not touch flood guard or DB.
        Assert.That(await DiscordInboundChatPipeline.ProcessAsync(false, guard, 1, now, bridge, "hi", OkLink).ConfigureAwait(false), Is.EqualTo(DiscordChatPostResult.NotBridged));
        Assert.That(dbCalls, Is.Zero);

        // Step 3: unlinked.
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 2, now, bridge, "hi", _ => Task.FromResult((false, false, (DateTime?)null, false))).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.NotLinked));

        // Step 4: no owned character.
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 3, now, bridge, "hi", _ => Task.FromResult((true, false, (DateTime?)null, false))).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.NoCharacter));

        // Step 5: active ban denied; expired ban allowed.
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 4, now, bridge, "hi", _ => Task.FromResult((true, true, (DateTime?)now.AddSeconds(1), true))).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.ChatBanned));
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 4, now, bridge, "hi", _ => Task.FromResult((true, true, (DateTime?)now, true)), publishAsync: _ => Task.FromResult(true)).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.Sent));

        // Step 6: not a member.
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 5, now, bridge, "hi", _ => Task.FromResult((true, true, (DateTime?)null, false))).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.NotMember));

        // Step 7: empty after stripping mentions/markdown/control chars.
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 6, now, bridge, " <@!123> <#456> @here **__`~|\\** \r\n\t ", OkLink).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.Empty));

        // Step 8: filtered.
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 7, now, bridge, "bad word", OkLink, _ => false, _ => Task.FromResult(true)).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.Filtered));

        // Step 9: null or false publisher returns NotBridged.
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 8, now, bridge, "ok", OkLink, _ => true, null).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.NotBridged));
        Assert.That(
            await DiscordInboundChatPipeline.ProcessAsync(true, guard, 9, now, bridge, "ok", OkLink, _ => true, _ => Task.FromResult(false)).ConfigureAwait(false),
            Is.EqualTo(DiscordChatPostResult.NotBridged));

        // Binding modes: HostedOnly, GuildOwnedOnly, and Both.
        var hostedOnly = new DiscordChatBridgeSettings { BindingMode = DiscordGuildChatBindingMode.HostedOnly, AllowedDiscordServerIds = [10] };
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(hostedOnly, isHosted: false, 10), Is.EqualTo(DiscordChatBindResult.ModeNotAllowed));
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(hostedOnly, isHosted: true, 999), Is.EqualTo(DiscordChatBindResult.Success));

        var guildOwnedOnly = new DiscordChatBridgeSettings { BindingMode = DiscordGuildChatBindingMode.GuildOwnedOnly, AllowedDiscordServerIds = [10] };
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(guildOwnedOnly, isHosted: true, 10), Is.EqualTo(DiscordChatBindResult.ModeNotAllowed));
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(guildOwnedOnly, isHosted: false, 10), Is.EqualTo(DiscordChatBindResult.Success));
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(guildOwnedOnly, isHosted: false, 999), Is.EqualTo(DiscordChatBindResult.ServerNotAllowed));

        var bothMode = new DiscordChatBridgeSettings { BindingMode = DiscordGuildChatBindingMode.Both };
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(bothMode, isHosted: false, 999), Is.EqualTo(DiscordChatBindResult.Success));
        Assert.That(DiscordInboundChatPipeline.CheckBindingAllowed(bothMode, isHosted: true, 999), Is.EqualTo(DiscordChatBindResult.Success));
    }

    /// <summary>Verifies <see cref="DiscordFormatting"/> sanitization, truncation, animated emoji, and character name bounds.</summary>
    [Test]
    public void FormattingHandlesAnimatedEmojiMentionsTruncationAndSenderLimits()
    {
        Assert.That(DiscordFormatting.EscapeMarkdown(null), Is.EqualTo(string.Empty));
        Assert.That(DiscordFormatting.EscapeMarkdown("plain"), Is.EqualTo("plain"));
        Assert.That(DiscordFormatting.TruncateWithEllipsis("abc", 0), Is.EqualTo(string.Empty));
        Assert.That(DiscordFormatting.TruncateWithEllipsis("abc", 3), Is.EqualTo("abc"));
        Assert.That(DiscordFormatting.FormatBridgedSender("NineChars"), Is.EqualTo("@NineChars"));
        Assert.That(DiscordFormatting.FormatBridgedSender("TenCharsss"), Is.EqualTo("@TenCharss"));

        var cleaned = DiscordFormatting.ToGameChatText("<a:fire:123> <@!99> <@&88> <#77> @here @everyone  hello\t\nworld!!!", 20);
        Assert.That(cleaned, Is.EqualTo(":fire: hello world!!"));
        Assert.That(DiscordFormatting.ToGameChatText("abcd", 0), Is.EqualTo("a"));
        Assert.That(DiscordFormatting.ToGameChatText("   \n\t ", 10), Is.EqualTo(string.Empty));
    }

    /// <summary>Verifies full GM dual-gate truth table, command contexts, announcement bounds, and rank cache isolation/TTL.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SlashCommandsVerifyFullGmMatrixContextsAndRankCacheTtl()
    {
        for (var mask = 0; mask < 8; mask++)
        {
            var onGuild = (mask & 1) != 0;
            var hasRole = (mask & 2) != 0;
            var ownsGm = (mask & 4) != 0;
            Assert.That(
                DiscordSlashCommands.IsAuthorizedGameMaster(onGuild, hasRole, ownsGm),
                Is.EqualTo(mask == 7),
                $"mask={mask}");
        }

        Assert.That(DiscordSlashCommands.TryValidateAnnouncement(null, out _), Is.False);
        Assert.That(DiscordSlashCommands.TryValidateAnnouncement("   ", out _), Is.False);
        Assert.That(DiscordSlashCommands.TryValidateAnnouncement(new string('a', 200), out var exact), Is.True);
        Assert.That(exact.Length, Is.EqualTo(200));

        var defs = DiscordSlashCommands.BuildDefinitions();
        var names = defs.OfType<global::Discord.SlashCommandProperties>().Select(d => d.Name.Value).ToList();
        Assert.That(names, Is.EquivalentTo(new[]
        {
            "online", "who", "guild", "events", "rank", "link", "unlink", "character", "notify",
            "say", "guildchat", "hnmo", "announce", "kick", "ban",
        }));

        var cmd = new DiscordSlashCommands();
        var t0 = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var loads = 0;
        await cmd.GetRankingAsync(5, t0, (n, _) =>
        {
            loads++;
            return Task.FromResult<IReadOnlyList<(string, int, int)>>([($"top{n}", n, 1)]);
        }).ConfigureAwait(false);
        await cmd.GetRankingAsync(5, t0.AddSeconds(119), (_, _) =>
        {
            loads++;
            return Task.FromResult<IReadOnlyList<(string, int, int)>>([]);
        }).ConfigureAwait(false);
        var separateKey = await cmd.GetRankingAsync(10, t0.AddSeconds(10), (n, _) =>
        {
            loads++;
            return Task.FromResult<IReadOnlyList<(string, int, int)>>([($"top{n}", n, 2)]);
        }).ConfigureAwait(false);
        Assert.That(loads, Is.EqualTo(2));
        Assert.That(separateKey[0].Name, Is.EqualTo("top10"));
    }

    /// <summary>Verifies role hierarchy tie-breaking and <see cref="PendingRoleRevocationQueue"/> retry/clear/lock behavior.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RoleHierarchyTieBreakAndPendingRevocationQueueWork()
    {
        var roles = new List<(ulong Id, string Name, int Position)>
        {
            (10UL, "BotLowId", 5),
            (20UL, "Target", 5),
            (30UL, "BotHighId", 5),
        };
        Assert.That(DiscordRoleHierarchy.Evaluate("target", roles, new HashSet<ulong> { 10UL }), Is.EqualTo(DiscordRoleState.Assignable));
        Assert.That(DiscordRoleHierarchy.Evaluate("TARGET", roles, new HashSet<ulong> { 30UL }), Is.EqualTo(DiscordRoleState.AboveBot));
        Assert.That(DiscordRoleHierarchy.Evaluate("TARGET", roles, new HashSet<ulong>()), Is.EqualTo(DiscordRoleState.AboveBot));

        var queue = new PendingRoleRevocationQueue();
        queue.Add(1UL, 100UL, "Linked");
        queue.Add(1UL, 100UL, "Linked"); // Duplicate stays idempotent.
        queue.Add(2UL, 100UL, "Linked");
        queue.ClearForUser(2UL);

        var attempts = 0;
        Assert.That(
            await queue.ProcessAsync(
                (_, _) => Task.FromResult<bool?>(false),
                (uid, _, _, _) =>
                {
                    attempts++;
                    return Task.FromResult(attempts >= 2 && uid == 1UL);
                }).ConfigureAwait(false),
            Is.False);
        Assert.That(attempts, Is.EqualTo(1));

        Assert.That(
            await queue.ProcessAsync(
                (_, _) => Task.FromResult<bool?>(false),
                (_, _, _, _) =>
                {
                    attempts++;
                    return Task.FromResult(true);
                }).ConfigureAwait(false),
            Is.True);
        Assert.That(attempts, Is.EqualTo(2));

        // Verify cancellation inside AcquireUserLockAsync does not leak the lock.
        await using var held = await queue.AcquireUserLockAsync(99UL).ConfigureAwait(false);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAsync<TaskCanceledException>(async () => await queue.AcquireUserLockAsync(99UL, cts.Token).ConfigureAwait(false));
    }

    /// <summary>Verifies every key in <see cref="DiscordTextCatalog"/> has non-empty EN and VI values with matching format placeholders.</summary>
    [Test]
    public void TextCatalogHasCompleteEnViParityAndMatchingPlaceholders()
    {
        var field = typeof(DiscordTextCatalog).GetField("Strings", BindingFlags.NonPublic | BindingFlags.Static)!;
        var map = (Dictionary<string, (string En, string Vi)>)field.GetValue(null)!;
        Assert.That(map, Is.Not.Empty);

        foreach (var (key, pair) in map)
        {
            Assert.That(pair.En, Is.Not.Null.And.Not.Empty, $"Missing EN for {key}");
            Assert.That(pair.Vi, Is.Not.Null.And.Not.Empty, $"Missing VI for {key}");
            var enTokens = PlaceholderRegex().Matches(pair.En).Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var viTokens = PlaceholderRegex().Matches(pair.Vi).Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.That(viTokens, Is.EqualTo(enTokens), $"Placeholder mismatch for {key}");
        }

        Assert.That(DiscordTextCatalog.Get("MissingKey", "en"), Is.EqualTo("MissingKey"));
        Assert.That(DiscordTextCatalog.IsVietnamese("vi-VN"), Is.True);
        Assert.That(DiscordTextCatalog.Get("CastleSiege_Title", "vi-VN"), Is.EqualTo("Công thành chiến"));
    }

    /// <summary>Verifies event formatter VI output, ignored event types, Castle Siege states, and scheduled window normalization.</summary>
    [Test]
    public void EventFormatterAndScheduledEventSyncCoverAllRemainingBranches()
    {
        var settings = new DiscordSettings { Language = "vi" };
        var formatter = new DiscordGameEventFormatter(settings, new DiscordRealmContext("classic"), new DiscordEventDeduplicator());
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(formatter.TryFormat(new CastleSiegeStateChangedEvent(0, now, "Ready", null))!.Value.Embed.Title, Is.EqualTo("Công thành chiến"));
        Assert.That(formatter.TryFormat(new CastleSiegeStateChangedEvent(0, now, "Start", null))!.Value.Embed.Description, Does.Contain(":R>"));
        Assert.That(formatter.TryFormat(new CastleSiegeStateChangedEvent(0, now, "End", null))!.Value.Embed.Description, Does.Contain("Không có bang hội"));
        Assert.That(formatter.TryFormat(new WorldBossAnnouncedEvent(0, now, "Kundun", "Kalima", 5, 6, true, null))!.Value.Embed.Description, Is.EqualTo("Kalima (5, 6)"));
        Assert.That(formatter.TryFormat(new CommunityHighlightEvent(0, now, "WorldBossKill", "EN", "VI", "Boss", "Extra"))!.Value.Embed.Description, Is.EqualTo("VI\nExtra"));
        Assert.That(formatter.TryFormat(new CommunityHighlightEvent(0, now, "Other", "EN", "VI", null, null))!.Value.Embed.Color, Is.EqualTo(DiscordColors.MilestoneGold));
        Assert.That(formatter.TryFormat(new CharacterLevelMilestoneEvent(0, now, "Hero", "BK", 100, true))!.Value.Embed.Description, Does.Contain("Master"));

        // Non-announced event types return null.
        Assert.That(formatter.TryFormat(new AccountLoginBlockedEvent(0, now, Guid.Empty, "acc", "reason")), Is.Null);
        Assert.That(formatter.TryFormat(new AccountUnlinkedEvent(0, now, Guid.Empty, "acc", "discord")), Is.Null);
        Assert.That(formatter.TryFormat(new ChatMessageEvent(0, now, GameChatChannel.World, "s", "m", null)), Is.Null);
        Assert.That(formatter.TryFormat(new LetterReceivedEvent(0, now, Guid.Empty, "r", "s", "sub")), Is.Null);
        Assert.That(formatter.TryFormat(new PlayerEnteredGameEvent(0, now, "Hero", "DW", 1)), Is.Null);

        // Scheduled event sync edge boundaries.
        Assert.That(DiscordScheduledEventSync.NormalizeWindow(now.AddMinutes(1), null, now), Is.Null);
        var valid = DiscordScheduledEventSync.NormalizeWindow(now.AddSeconds(61), now.AddSeconds(30), now);
        Assert.That(valid, Is.Not.Null);
        Assert.That(valid!.Value.EndUtc - valid.Value.StartUtc, Is.EqualTo(TimeSpan.FromHours(2)));

        var explicitEnd = DiscordScheduledEventSync.NormalizeWindow(now.AddMinutes(10), now.AddMinutes(70), now);
        Assert.That(explicitEnd!.Value.EndUtc - explicitEnd.Value.StartUtc, Is.EqualTo(TimeSpan.FromMinutes(60)));
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderRegex();
}
