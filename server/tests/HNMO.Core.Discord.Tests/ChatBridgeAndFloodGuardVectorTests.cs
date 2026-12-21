// <copyright file="ChatBridgeAndFloodGuardVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Verifies all 44 vectors in <c>chat-bridge-and-flood-guard.json</c> plus end-to-end inbound pipeline rules.
/// </summary>
[TestFixture]
public sealed class ChatBridgeAndFloodGuardVectorTests
{
    /// <summary>Executes all 10 ToGame text sanitization vectors.</summary>
    [Test]
    public void ToGameTextVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("chat-bridge-and-flood-guard.json");
        var vectors = doc.RootElement.GetProperty("toGameText");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(10));

        foreach (var item in vectors.EnumerateArray())
        {
            var actual = DiscordChatText.ToGame(item.GetProperty("input").GetString(), item.GetProperty("maxLength").GetInt32());
            Assert.That(actual, Is.EqualTo(item.GetProperty("output").GetString()));
        }
    }

    /// <summary>Executes both ToDiscord formatting vectors.</summary>
    [Test]
    public void ToDiscordTextVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("chat-bridge-and-flood-guard.json");
        var vectors = doc.RootElement.GetProperty("toDiscordText");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(2));

        foreach (var item in vectors.EnumerateArray())
        {
            Assert.That(
                DiscordChatText.ToDiscord(item.GetProperty("sender").GetString()!, item.GetProperty("message").GetString()!),
                Is.EqualTo(item.GetProperty("output").GetString()));
        }
    }

    /// <summary>Executes all 4 ToGameSender vectors.</summary>
    [Test]
    public void ToGameSenderVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("chat-bridge-and-flood-guard.json");
        var vectors = doc.RootElement.GetProperty("toGameSender");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(4));

        foreach (var item in vectors.EnumerateArray())
        {
            var sender = BridgedChatSender.Format(item.GetProperty("characterName").GetString()!);
            Assert.That(sender, Is.EqualTo(item.GetProperty("sender").GetString()));
            Assert.That(BridgedChatSender.IsBridged(sender), Is.EqualTo(item.GetProperty("isBridged").GetBoolean()));
        }
    }

    /// <summary>Executes all 6 character name and bridged prefix vectors.</summary>
    [Test]
    public void CharacterNameAndBridgedPrefixVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("chat-bridge-and-flood-guard.json");
        var vectors = doc.RootElement.GetProperty("characterNameAndBridgedPrefix");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(6));

        foreach (var item in vectors.EnumerateArray())
        {
            var name = item.GetProperty("name").GetString()!;
            var regex = item.GetProperty("regex").ValueKind == JsonValueKind.Null ? null : item.GetProperty("regex").GetString();
            Assert.That(BridgedChatSender.IsAllowedInCharacterName(name), Is.EqualTo(item.GetProperty("allowedInCharacterName").GetBoolean()), name);
            Assert.That(BridgedChatSender.IsValidCharacterName(name, regex), Is.EqualTo(item.GetProperty("isValidCharacterName").GetBoolean()), name);
            Assert.That(BridgedChatSender.IsBridged(name), Is.EqualTo(item.GetProperty("isBridged").GetBoolean()), name);
            Assert.That(BridgedChatSender.StripPrefix(name), Is.EqualTo(item.GetProperty("strippedName").GetString()), name);
        }
    }

    /// <summary>Executes all 8 flood guard vectors (6 timeline + 1 clamp + 1 sweep).</summary>
    [Test]
    public void FloodGuardVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("chat-bridge-and-flood-guard.json");
        var fg = doc.RootElement.GetProperty("floodGuard");

        var clock = TestSupport.CreateFixedClock();
        var guard = new DiscordFloodGuard(2, clock);
        var start = clock.GetUtcNow();
        foreach (var step in fg.GetProperty("limit2Timeline").EnumerateArray())
        {
            var targetTime = start.AddSeconds(step.GetProperty("tSeconds").GetInt32());
            clock.Advance(targetTime - clock.GetUtcNow());
            Assert.That(guard.TryRegister(step.GetProperty("user").GetUInt64()), Is.EqualTo(step.GetProperty("allowed").GetBoolean()), $"step {step.GetProperty("step").GetInt32()}");
        }

        // Zero clamped to 1.
        var clamped = new DiscordFloodGuard(0, clock);
        var clampExpected = fg.GetProperty("limitZeroClampedToOne");
        Assert.That(clamped.TryRegister(1), Is.EqualTo(clampExpected[0].GetBoolean()));
        Assert.That(clamped.TryRegister(1), Is.EqualTo(clampExpected[1].GetBoolean()));

        // Sweep runs on 100th registration.
        var sweepClock = TestSupport.CreateFixedClock();
        var sweepGuard = new DiscordFloodGuard(5, sweepClock);
        for (ulong i = 1; i <= 99; i++)
        {
            sweepGuard.TryRegister(i);
        }

        Assert.That(sweepGuard.TrackedUserCount, Is.EqualTo(fg.GetProperty("sweep").GetProperty("before100thRegistration").GetInt32()));
        sweepClock.Advance(TimeSpan.FromMinutes(2));
        sweepGuard.TryRegister(999);
        Assert.That(sweepGuard.TrackedUserCount, Is.EqualTo(fg.GetProperty("sweep").GetProperty("after100thRegistrationAfter2Min").GetInt32()));
    }

    /// <summary>Executes all 12 binding mode and allowlist vectors.</summary>
    [Test]
    public void BindingModeVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("chat-bridge-and-flood-guard.json");
        var vectors = doc.RootElement.GetProperty("bindingModeChecks");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(12));

        foreach (var item in vectors.EnumerateArray())
        {
            var mode = Enum.Parse<DiscordGuildChatBindingMode>(item.GetProperty("mode").GetString()!);
            var allowedList = item.GetProperty("allowedList").EnumerateArray().Select(static x => x.GetUInt64()).ToList();
            var settings = new DiscordChatBridgeSettings
            {
                BindingMode = mode,
                AllowedDiscordServerIds = allowedList,
            };

            var actual = DiscordChatBridge.CheckAllowed(settings, item.GetProperty("isHosted").GetBoolean(), item.GetProperty("serverId").GetUInt64());
            var expected = item.GetProperty("result").GetString()!;
            Assert.That(actual == DiscordChatBindResult.Success ? "Allowed" : actual.ToString(), Is.EqualTo(expected));
        }
    }

    /// <summary>Executes both hosted channel permission planning vectors.</summary>
    [Test]
    public void HostedChannelPermissionVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("chat-bridge-and-flood-guard.json");
        var perms = doc.RootElement.GetProperty("hostedChannelPermissions");

        // Normal scenario: current {1, 2, 3}, desired {1, 2, 4, 5}, mod=2 -> remove 3, add/update 1,2,4,5.
        var normal = DiscordHostedChannelPermissions.Plan(
            nonUserAndBotOverwriteCount: 2,
            currentUserOverwrites: new Dictionary<ulong, ulong> { [1] = 0, [2] = 0, [3] = 0 },
            desiredMemberUserIds: new HashSet<ulong> { 1, 2, 4, 5 },
            moderatorUserId: 2);

        var expectedNormal = perms.GetProperty("normal");
        Assert.That(normal.Removals, Is.EqualTo(expectedNormal.GetProperty("removals").EnumerateArray().Select(static x => x.GetUInt64()).ToArray()));
        Assert.That(normal.NotFitting, Is.Empty);
        var expectedChanges = expectedNormal.GetProperty("changes");
        Assert.That(normal.Changes.Count, Is.EqualTo(expectedChanges.GetArrayLength()));
        for (var i = 0; i < expectedChanges.GetArrayLength(); i++)
        {
            Assert.That(normal.Changes[i].UserId, Is.EqualTo(expectedChanges[i].GetProperty("UserId").GetUInt64()));
            Assert.That(normal.Changes[i].Allow, Is.EqualTo(expectedChanges[i].GetProperty("allow").GetUInt64()));
            Assert.That(normal.Changes[i].Deny, Is.EqualTo(expectedChanges[i].GetProperty("deny").GetUInt64()));
            Assert.That(normal.Changes[i].CanManageMessages.ToString(), Is.EqualTo(expectedChanges[i].GetProperty("canManageMessages").GetString()));
        }

        // Full channel moderator-first scenario: 499 slots occupied -> 1 free slot goes to moderator 9, user 4 overflows.
        var full = DiscordHostedChannelPermissions.Plan(
            nonUserAndBotOverwriteCount: 499,
            currentUserOverwrites: new Dictionary<ulong, ulong>(),
            desiredMemberUserIds: new HashSet<ulong> { 4, 9 },
            moderatorUserId: 9);

        var expectedFull = perms.GetProperty("fullChannelModeratorFirst");
        Assert.That(full.Removals, Is.Empty);
        Assert.That(full.Changes.Single().UserId, Is.EqualTo(expectedFull.GetProperty("changes")[0].GetProperty("UserId").GetUInt64()));
        Assert.That(full.Changes.Single().CanManageMessages.ToString(), Is.EqualTo(expectedFull.GetProperty("changes")[0].GetProperty("canManageMessages").GetString()));
        Assert.That(full.NotFitting, Is.EqualTo(expectedFull.GetProperty("notFitting").EnumerateArray().Select(static x => x.GetUInt64()).ToArray()));
    }

    /// <summary>Verifies flood guard runs before DB queries, filter plug-in cancels, and RemoveAsync(null, null) throws.</summary>
    [Test]
    public async Task InboundPipelineEnforcesOrderAndSafetyGuardsAsync()
    {
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var accId = Guid.NewGuid();
        ctx.Links.Add(new AccountExternalLink { AccountId = accId, Provider = "discord", ExternalUserId = "1", CharacterName = "Hero" });
        ctx.CharacterAccounts["Hero"] = accId;

        var publisher = new TestSupport.FakeEventPublisher();
        var store = new GuildChatBindingStore(() => ctx, DiscordRealmProfile.ForSeason("s6"));
        var settings = new DiscordChatBridgeSettings { MaximumMessagesPerMinute = 1, MaximumMessageLength = 50 };
        var cancelFilter = new CancelFilter();
        var bridge = new DiscordChatBridge(settings, store, () => ctx, () => 777UL, publisher, filters: [cancelFilter], timeProvider: TestSupport.CreateFixedClock());

        // Filtered message rejected.
        cancelFilter.ShouldCancel = true;
        var (filteredResult, _, _) = await bridge.PostToGameAsync(1, 777UL, "hello").ConfigureAwait(false);
        Assert.That(filteredResult, Is.EqualTo(DiscordChatPostResult.Filtered));

        // Second call within 60s hits TooFast BEFORE hitting DB again.
        var dbCallsBefore = ctx.DbCallCount;
        var (fastResult, _, _) = await bridge.PostToGameAsync(1, 777UL, "spam").ConfigureAwait(false);
        Assert.That(fastResult, Is.EqualTo(DiscordChatPostResult.TooFast));
        Assert.That(ctx.DbCallCount, Is.EqualTo(dbCallsBefore));

        // RemoveAsync(null, null) refuses to wipe all bindings.
        Assert.ThrowsAsync<ArgumentException>(async () => await store.RemoveAsync(null, null).ConfigureAwait(false));
    }

    /// <summary>Verifies hosted channel slug naming for Guild and Alliance scopes.</summary>
    [Test]
    public void HostedChannelNameFormattingMatchesSpec()
    {
        Assert.That(DiscordHostedChannelPermissions.BuildChannelName(GuildChatScope.Guild, "My Guild!"), Is.EqualTo("guild-my-guild"));
        Assert.That(DiscordHostedChannelPermissions.BuildChannelName(GuildChatScope.Alliance, "Iron_Fist"), Is.EqualTo("alliance-iron-fist"));
    }

    /// <summary>Verifies <c>/say</c> echoes sanitized chat to Discord on <c>Sent</c> and suppresses echo on failure in EN and VI.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task SaySlashCommandEchoesOnSentAndSuppressesEchoOnFailureAsync(string lang)
    {
        var culture = DiscordLocalization.ResolveCulture(lang);
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var accId = Guid.NewGuid();
        ctx.Links.Add(new AccountExternalLink { AccountId = accId, Provider = "discord", ExternalUserId = "55", CharacterName = "Hero_1" });
        ctx.CharacterAccounts["Hero_1"] = accId;

        var publisher = new TestSupport.FakeEventPublisher();
        var store = new GuildChatBindingStore(() => ctx, DiscordRealmProfile.ForSeason("s6"));
        var settings = new DiscordChatBridgeSettings { MaximumMessagesPerMinute = 10, MaximumMessageLength = 50 };
        var bridge = new DiscordChatBridge(settings, store, () => ctx, () => 888UL, publisher, timeProvider: TestSupport.CreateFixedClock());

        var echoes = new List<string>();

        // Invoked outside guild text channel -> NotBridged, no echo.
        var dmReply = await bridge.ExecuteSaySlashAsync(55, 888UL, isGuildTextChannel: false, "hello", culture, (line, _) =>
        {
            echoes.Add(line);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        Assert.That(dmReply.Description, Is.EqualTo(DiscordLocalization.Get("Chat_NotBridged", culture)));
        Assert.That(echoes, Is.Empty);
        Assert.That(publisher.WorldMessages, Is.Empty);

        // Valid world-chat /say -> publishes @Hero_1 to game AND echoes escaped **Hero\_1**: hi there to Discord channel.
        var sentReply = await bridge.ExecuteSaySlashAsync(55, 888UL, isGuildTextChannel: true, "  *hi*   there @everyone ", culture, (line, _) =>
        {
            echoes.Add(line);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        Assert.That(sentReply.Description, Is.EqualTo(DiscordLocalization.Format("Chat_Sent", culture, "Hero\\_1")));
        Assert.That(publisher.WorldMessages.Single(), Is.EqualTo(("@Hero_1", "hi there")));
        Assert.That(echoes.Single(), Is.EqualTo("**Hero\\_1**: hi there"));

        // Empty after sanitization -> Chat_Empty, no second echo.
        var emptyReply = await bridge.ExecuteSaySlashAsync(55, 888UL, isGuildTextChannel: true, "***", culture, (line, _) =>
        {
            echoes.Add(line);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        Assert.That(emptyReply.Description, Is.EqualTo(DiscordLocalization.Get("Chat_Empty", culture)));
        Assert.That(echoes.Count, Is.EqualTo(1));
    }

    /// <summary>Verifies <c>/guildchat bind</c>, <c>/guildchat create</c>, and <c>/guildchat unbind</c> subcommand flows, gates, race cleanup, and offline recovery in EN and VI.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task GuildChatSubcommandsBindCreateAndUnbindMatchSpecAsync(string lang)
    {
        var culture = DiscordLocalization.ResolveCulture(lang);
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var guildCtx = new TestSupport.FakeDiscordGuildContext();
        var masterAccountId = Guid.NewGuid();
        var memberAccountId = Guid.NewGuid();
        var masterGuildId = Guid.NewGuid();
        var allyGuildId = Guid.NewGuid();

        ctx.CharacterAccounts["MasterHero"] = masterAccountId;
        ctx.CharacterAccounts["MemberElf"] = memberAccountId;
        ctx.Links.Add(new AccountExternalLink
        {
            Id = Guid.NewGuid(),
            AccountId = masterAccountId,
            Provider = "discord",
            ExternalUserId = "101",
            CharacterName = "MasterHero",
        });
        ctx.Links.Add(new AccountExternalLink
        {
            Id = Guid.NewGuid(),
            AccountId = memberAccountId,
            Provider = "discord",
            ExternalUserId = "202",
            CharacterName = "MemberElf",
        });

        guildCtx.GuildNames[masterGuildId] = "Legends";
        guildCtx.GuildNames[allyGuildId] = "Vanguard";
        guildCtx.Memberships["MasterHero"] = new GuildMembership(Guid.NewGuid(), GuildId: masterGuildId, Position: GuildPosition.GuildMaster, AllianceMasterGuildId: masterGuildId);
        guildCtx.Memberships["MemberElf"] = new GuildMembership(Guid.NewGuid(), GuildId: masterGuildId, Position: default, AllianceMasterGuildId: masterGuildId);
        guildCtx.Alliances[masterGuildId] = [new HNMO.DataModel.Entities.Guild { Id = allyGuildId, Name = "Vanguard" }];

        var settings = new DiscordChatBridgeSettings { BindingMode = DiscordGuildChatBindingMode.Both };
        var store = new GuildChatBindingStore(() => ctx, DiscordRealmProfile.ForSeason("s6"), TestSupport.CreateFixedClock());
        var bridge = new DiscordChatBridge(
            settings,
            store,
            () => ctx,
            () => null,
            createGuildContext: () => guildCtx,
            timeProvider: TestSupport.CreateFixedClock());

        var hosted = new FakeHostedGuildAdapter(500UL);

        // 1. DM invocation rejected with Bind_NotInChannel.
        var dmRes = await bridge.ExecuteGuildChatSlashAsync("bind", null, 101, null, 700UL, true, true, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(dmRes.Description, Is.EqualTo(DiscordLocalization.Get("Bind_NotInChannel", culture)));

        // 2. /guildchat bind on the hosted routing server directs user to /guildchat create (Bind_UseCreate).
        var onHostedRes = await bridge.ExecuteGuildChatSlashAsync("bind", null, 101, 500UL, 700UL, true, true, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(onHostedRes.Description, Is.EqualTo(DiscordLocalization.Get("Bind_UseCreate", culture)));

        // 3. /guildchat bind on guild-owned server without ManageChannel rejected with Bind_ManageChannelRequired.
        var noPermRes = await bridge.ExecuteGuildChatSlashAsync("bind", null, 101, 600UL, 701UL, true, false, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(noPermRes.Description, Is.EqualTo(DiscordLocalization.Get("Bind_ManageChannelRequired", culture)));

        // 4. /guildchat bind succeeds for guild master on external server 600, channel 701.
        var bindGuildOk = await bridge.ExecuteGuildChatSlashAsync("bind", "guild", 101, 600UL, 701UL, true, true, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(bindGuildOk.Description, Is.EqualTo(DiscordLocalization.Format("Bind_GuildBound", culture, "Legends")));

        // 5. Re-binding same guild to another channel returns AlreadyBound referencing <#701>.
        var alreadyBound = await bridge.ExecuteGuildChatSlashAsync("bind", "guild", 101, 600UL, 702UL, true, true, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(alreadyBound.Description, Does.Contain("<#701>"));

        // 6. /guildchat unbind by non-master without ManageChannel rejected; unbind by master succeeds (ignoring optional scope="alliance").
        var unbindDenied = await bridge.ExecuteGuildChatSlashAsync("unbind", "alliance", 202, 600UL, 701UL, true, false, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(unbindDenied.Description, Is.EqualTo(DiscordLocalization.Get("Bind_NotGuildMaster", culture)));

        var unbindOk = await bridge.ExecuteGuildChatSlashAsync("unbind", "alliance", 101, 600UL, 701UL, true, false, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(unbindOk.Description, Is.EqualTo(DiscordLocalization.Get("Bind_Unbound", culture)));

        // 7. /guildchat create when routing server unavailable returns Bind_HostedServerUnavailable.
        var unavailable = await bridge.ExecuteGuildChatSlashAsync("create", "guild", 101, 500UL, 700UL, true, false, null, null, culture).ConfigureAwait(false);
        Assert.That(unavailable.Description, Is.EqualTo(DiscordLocalization.Get("Bind_HostedServerUnavailable", culture)));

        // 8. /guildchat create succeeds for guild & overflow (>500) appends Bind_TooManyMembers on alliance create.
        var createGuild = await bridge.ExecuteGuildChatSlashAsync("create", "guild", 101, 500UL, 700UL, true, false, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(hosted.CreatedSlugs, Does.Contain("guild-legends"));
        Assert.That(createGuild.Description, Is.EqualTo(DiscordLocalization.Format("Bind_Created", culture, "Legends", "<#9001>")));

        // Simulate hosted channel 9001 deleted while bot offline (spec §6): next /guildchat create purges stale binding and creates replacement #9002.
        hosted.ExistingChannels.Remove(9001UL);
        var recreatedGuild = await bridge.ExecuteGuildChatSlashAsync("create", "guild", 101, 500UL, 700UL, true, false, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(recreatedGuild.Description, Is.EqualTo(DiscordLocalization.Format("Bind_Created", culture, "Legends", "<#9002>")));

        // Alliance create with overflow warning (>500 members).
        hosted.SimulatedOverflowCount = 4;
        var createAlliance = await bridge.ExecuteGuildChatSlashAsync("create", "alliance", 101, 500UL, 700UL, true, false, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(hosted.CreatedSlugs, Does.Contain("alliance-legends"));
        Assert.That(createAlliance.Description, Does.Contain("<#9003>"));
        Assert.That(createAlliance.Description, Does.Contain("500"));

        // Race cleanup: if a concurrent bind inserts between FindByGuild and BindAsync, newly created channel is deleted.
        _ = await bridge.ExecuteGuildChatSlashAsync("unbind", null, 101, 500UL, 9002UL, true, true, 500UL, hosted, culture).ConfigureAwait(false);
        hosted.OnCreateHook = async () =>
        {
            _ = await store.BindAsync(masterGuildId, GuildChatScope.Guild, 500UL, 9999UL, true, "MasterHero").ConfigureAwait(false);
        };
        var raced = await bridge.ExecuteGuildChatSlashAsync("create", "guild", 101, 500UL, 700UL, true, false, 500UL, hosted, culture).ConfigureAwait(false);
        Assert.That(raced.Description, Does.Contain("<#9999>"));
        Assert.That(hosted.DeletedChannels, Does.Contain(9004UL));
    }

    private sealed class CancelFilter : IExternalChatMessageReceivedPlugIn
    {
        public bool ShouldCancel { get; set; }

        public void ExternalChatMessageReceived(string senderName, string message, GameChatChannel channel, CancelEventArgs cancelEventArgs)
        {
            if (this.ShouldCancel)
            {
                cancelEventArgs.Cancel = true;
            }
        }
    }

    private sealed class FakeHostedGuildAdapter(ulong guildId) : IHnmoHostedGuildAdapter
    {
        private ulong _nextChannelId = 9000;

        public ulong GuildId => guildId;

        public HashSet<ulong> ExistingChannels { get; } = [];

        public List<string> CreatedSlugs { get; } = [];

        public List<ulong> DeletedChannels { get; } = [];

        public int SimulatedOverflowCount { get; set; }

        public Func<ValueTask>? OnCreateHook { get; set; }

        public ValueTask<bool> ChannelExistsAsync(ulong channelId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.ExistingChannels.Contains(channelId));

        public async ValueTask<ulong> CreateHostedChannelAsync(string channelName, CancellationToken cancellationToken = default)
        {
            var id = ++this._nextChannelId;
            this.CreatedSlugs.Add(channelName);
            this.ExistingChannels.Add(id);
            if (this.OnCreateHook is not null)
            {
                await this.OnCreateHook().ConfigureAwait(false);
            }

            return id;
        }

        public ValueTask DeleteChannelAsync(ulong channelId, CancellationToken cancellationToken = default)
        {
            this.ExistingChannels.Remove(channelId);
            this.DeletedChannels.Add(channelId);
            return ValueTask.CompletedTask;
        }

        public ValueTask<int> SyncHostedChannelMembersAsync(
            ulong channelId,
            Guid persistentGuildId,
            GuildChatScope scope,
            ulong? moderatorUserId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.SimulatedOverflowCount);
    }
}
