// <copyright file="GuildActionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Guilds;

using System.Collections.Immutable;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;

/// <summary>Tests for founding, joining and leaving guilds.</summary>
[TestFixture]
internal class GuildActionTests : ActionTestBase
{
    private readonly byte[] _emblem = [.. Enumerable.Range(0, 32).Select(x => (byte)x)];

    private OtherServers Servers => this.World.Servers;

    [SetUp]
    public void SetUpLevel()
    {
        this.SetLevel(150);
        this.TakeAll();
    }

    /// <summary>The guild server gets everything it needs. It tells the position itself.</summary>
    [Test]
    public async Task CreateAsync()
    {
        byte[]? emblem = null;
        this.Servers.Answers["CreateGuildAsync"] = args =>
        {
            emblem = (byte[])args[3]!;
            return true;
        };
        await this.CreateAsync("Lions").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "guild None" }));
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(new[] { "GuildExistsAsync Lions", $"CreateGuildAsync Lions A {this.Player.SelectedCharacter!.Id} System.Byte[] 3" }));
        Assert.That(emblem, Is.EqualTo(this._emblem));
        Assert.That(this.Player.GuildStatus, Is.Null);
    }

    /// <summary>Everything which prevents it before the guild server is asked, but the client is told.</summary>
    [TestCase("guild")]
    [TestCase("level")]
    [TestCase("empty")]
    [TestCase("blank")]
    [TestCase("banned")]
    [TestCase("exists")]
    [TestCase("failed")]
    public async Task CreateFailsAsync(string reason)
    {
        this.Servers.Answers["CreateGuildAsync"] = _ => reason != "failed";
        this.Servers.Answers["GuildExistsAsync"] = _ => reason == "exists";
        this.World.GuildRules = new Rules { IsAllowed = reason != "banned" };
        this.Player.GuildStatus = reason == "guild" ? new(4, GuildPosition.NormalMember) : null;
        this.SetLevel(reason == "level" ? 149 : 150);
        this.TakeAll();
        await this.CreateAsync(reason == "empty" ? string.Empty : reason == "blank" ? "  " : "Lions").ConfigureAwait(false);
        string[] text = reason == "level" ? ["BlueNormal: You need level 150 to create a guild."] : [];
        var expectedError = reason == "guild" ? "guild AlreadyInGuild" : "guild GuildAlreadyExist";
        Assert.That(this.Views.TakeLog(), Is.EqualTo(text.Append(expectedError)));
        Assert.That(this.Servers.TakeLog(), Has.Length.EqualTo(reason == "exists" ? 1 : reason == "failed" ? 2 : 0));
    }

    /// <summary>Without the limits for guilds, level 150 is needed.</summary>
    [Test]
    public void UsualLevel() => Assert.That(GuildRules.Instance.MinimumLevelToCreate, Is.EqualTo(150));

    /// <summary>The host can choose another level.</summary>
    [Test]
    public async Task OtherLevelAsync()
    {
        this.Servers.Answers["CreateGuildAsync"] = _ => true;
        this.World.GuildRules = new Rules { MinimumLevelToCreate = 151 };
        await this.CreateAsync("Lions").ConfigureAwait(false);
        this.SetLevel(151);
        await this.CreateAsync("Lions").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("guild")), Is.EqualTo(new[] { "guild GuildAlreadyExist", "guild None" }));
    }

    /// <summary>A plug-in can prevent both, and tells the player why itself.</summary>
    [Test]
    public async Task PreventedAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IGuildCreatingPlugIn, Prevention>();
        this.World.PlugInManager.RegisterPlugIn<IGuildJoinRequestingPlugIn, Prevention>();
        await this.CreateAsync("Lions").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>())));
        var (master, views) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var _ = master.ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), views.TakeLog(), master.PlayerState.CurrentState), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>(), PlayerState.EnteredWorld)));
        Assert.That(Prevention.Seen, Is.EqualTo(new[] { "Lions by A", "A to M" }));
    }

    /// <summary>With the limits for guilds only their level counts. The NPC doesn't look at it. With 0 everybody can found one.</summary>
    /// <param name="minimum">The level of the settings; <c>null</c> for the usual one.</param>
    /// <param name="level">The level of the player.</param>
    /// <param name="isPossible">Whether the guild is founded.</param>
    [TestCase(null, 149, false)]
    [TestCase(null, 150, true)]
    [TestCase(20, 19, false)]
    [TestCase(20, 20, true)]
    [TestCase(0, 1, true)]
    public async Task LevelLimitAsync(int? minimum, int level, bool isPossible)
    {
        this.Servers.Answers["CreateGuildAsync"] = _ => true;
        this.AddLimits(minimum is { } value ? new() { MinimumCreateLevel = value } : new());
        this.SetLevel(level);
        this.TakeAll();
        await this.CreateAsync("Lions").ConfigureAwait(false);
        var text = $"BlueNormal: You need level {minimum ?? 150} to create a guild.";
        Assert.That(this.Views.TakeLog(), Is.EqualTo(isPossible ? new[] { "guild None" } : [text, "guild GuildAlreadyExist"]));
        await this.AnswerAsync(Answer.ShowDialog).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "guild creation" }));
        var args = new GuildCreatingArgs(this.Player, "Lions");
        await new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<GuildLimitsPlugIn>()!.GuildCreatingAsync(args).ConfigureAwait(false);
        Assert.That((args.Cancel, this.Views.TakeLog().SingleOrDefault()), Is.EqualTo((!isPossible, isPossible ? null : text)));
    }

    /// <summary>Nobody can ask to join a guild which is full.</summary>
    /// <param name="maximum">The highest number of members; <c>null</c> for the usual one.</param>
    /// <param name="members">The number of members.</param>
    /// <param name="isFull">Whether it's full.</param>
    [TestCase(null, 79, false)]
    [TestCase(null, 80, true)]
    [TestCase(3, 2, false)]
    [TestCase(3, 4, true)]
    [TestCase(0, 500, false)]
    public async Task MemberLimitAsync(int? maximum, int members, bool isFull)
    {
        this.Servers.Answers["GetGuildListAsync"] = x => ImmutableList.CreateRange(Enumerable.Repeat(new GuildListEntry(), (uint)x[0]! == 9 ? members : 0));
        this.AddLimits(maximum is { } value ? new() { MaximumMembers = value } : new());
        var (master, views) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var _ = master.ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(isFull ? new[] { "join GuildFull" } : []));
        Assert.That(views.TakeLog(), Has.Length.EqualTo(isFull ? 0 : 1));
    }

    /// <summary>During the dialog with the NPC for guilds it's possible, with another NPC or while dead it isn't.</summary>
    [Test]
    public async Task PlaceAsync()
    {
        this.Servers.Answers["CreateGuildAsync"] = _ => true;
        await this.TalkAsync(NpcWindow.GuildMaster).ConfigureAwait(false);
        await this.AnswerAsync(Answer.ShowDialog).ConfigureAwait(false);
        await this.CreateAsync("Lions").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "guild creation", "guild None" }));
        await this.AnswerAsync(Answer.Cancel).ConfigureAwait(false);
        Assert.That((this.Player.OpenedNpc, this.Player.PlayerState.CurrentState), Is.EqualTo(((object?)null, PlayerState.EnteredWorld)));
        await this.AnswerAsync(Answer.ShowDialog).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "guild creation" }));

        var other = await this.TalkAsync(NpcWindow.LegacyQuest).ConfigureAwait(false);
        await this.AnswerAsync(Answer.ShowDialog).ConfigureAwait(false);
        await this.AnswerAsync(Answer.Cancel).ConfigureAwait(false);
        await this.CreateAsync("Lions").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.OpenedNpc), Is.EqualTo((Array.Empty<string>(), other)));
        await new PlayerActions.CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        await this.KillAsync().ConfigureAwait(false);
        await this.CreateAsync("Lions").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>The members are sorted by position, then by name.</summary>
    [Test]
    public async Task ListAsync()
    {
        await this.ListMembersAsync().ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.Empty);
        this.Player.GuildStatus = new(4, GuildPosition.NormalMember);
        await this.ListMembersAsync().ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), new[] { "GetGuildAsync 4" })));
        this.Servers.Answers["GetGuildAsync"] = _ => new Guild { Name = "Lions" };
        this.Servers.Answers["GetGuildListAsync"] = _ => ImmutableList.Create(
            Entry("c", GuildPosition.NormalMember),
            Entry("B", GuildPosition.NormalMember),
            Entry("z", GuildPosition.BattleMaster),
            Entry("y", GuildPosition.AssistantMaster),
            Entry("x", GuildPosition.GuildMaster));
        await this.ListMembersAsync().ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "guild Lions: x y z B c" }));
        await new GuildInfoRequestAction().RequestGuildInfoAsync(this.Player, 77).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "guild info 77" }));

        static GuildListEntry Entry(string name, GuildPosition position) => new() { PlayerName = name, PlayerPosition = position };
    }

    /// <summary>The master takes others out, everybody leaves alone, and without its master the guild ends.</summary>
    [TestCase(GuildPosition.GuildMaster, "B", "KickSucceeded")]
    [TestCase(GuildPosition.GuildMaster, "A", "GuildDisband")]
    [TestCase(GuildPosition.NormalMember, "A", "KickSucceeded")]
    [TestCase(GuildPosition.NormalMember, "B", "FailedBecausePlayerIsNotGuildMaster")]
    [TestCase(GuildPosition.AssistantMaster, "B", "FailedBecausePlayerIsNotGuildMaster")]
    [TestCase(GuildPosition.BattleMaster, "a", "FailedBecausePlayerIsNotGuildMaster")]
    public async Task KickAsync(GuildPosition position, string name, string expected)
    {
        this.Player.GuildStatus = new(4, position);
        this.Player.Account!.SecurityCode = "1234567";

        // The guild server gives the own identifier for a guild without an alliance.
        this.Servers.Answers["GetPersistentAllianceMasterGuildIdAsync"] = _ => Guid.NewGuid();
        this.Servers.Answers["GetGuildAsync"] = _ => new Guild();
        await this.KickAsync(name, "1234567").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"kick {expected}" }));
        Assert.That(this.Servers.TakeLog().Contains($"KickMemberAsync 4 {name}"), Is.EqualTo(!expected.StartsWith("Failed")));
    }

    /// <summary>Without a guild nothing happens. The code can be the password, and an empty code is never right.</summary>
    [Test]
    public async Task CodeAsync()
    {
        await this.KickAsync("A", string.Empty).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        this.Player.GuildStatus = new(4, GuildPosition.NormalMember);
        await this.KickAsync("A", string.Empty).ConfigureAwait(false);
        this.Player.Account!.SecurityCode = "1234567";
        await this.KickAsync("A", "7654321").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(Enumerable.Repeat(new[] { "BlueNormal: " + GameLogic.Properties.PlayerMessage.WrongSecurityCode, "kick Failed" }, 2).SelectMany(x => x)));
        Assert.That(this.Servers.TakeLog(), Is.Empty);
        this.Player.Account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("another", 4);
        await this.KickAsync("A", "another").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((new[] { "kick KickSucceeded" }, new[] { "KickMemberAsync 4 A" })));
    }

    /// <summary>The owner of the castle and a member of an alliance can't end the guild, but still take others out.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task CantDisbandAsync(bool ownsCastle)
    {
        this.World.GuildRules = new Rules { Castle = ownsCastle ? 4u : 5u };
        this.Servers.Answers["GetPersistentAllianceMasterGuildIdAsync"] = _ => Guid.NewGuid();
        this.Servers.Answers["GetGuildAsync"] = _ => new Guild { AllianceGuild = ownsCastle ? null : new Guild() };
        this.Player.GuildStatus = new(4, GuildPosition.GuildMaster);
        this.Player.Account!.SecurityCode = "1234567";
        await this.KickAsync("A", "1234567").ConfigureAwait(false);
        var text = ownsCastle ? "Your guild owns the castle and can't be given up now." : "Your guild is in an alliance. Leave the alliance before you give up the guild.";
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: " + text, "kick Failed" }));
        await this.KickAsync("B", "1234567").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "kick KickSucceeded" }));
        Assert.That(this.Servers.TakeLog().Where(x => x.StartsWith("Kick")), Is.EqualTo(new[] { "KickMemberAsync 4 B" }));
    }

    /// <summary>The master is asked, and after a yes the guild server adds the member.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task JoinAsync(bool isAccepted)
    {
        this.SetLevel(6);
        this.Servers.Answers["CreateGuildMemberAsync"] = _ => true;
        var (master, views) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var _ = master.ConfigureAwait(false);
        await AnswerRequestAsync(master, true).ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), views.TakeLog()), Is.EqualTo((Array.Empty<string>(), new[] { "may A join?" })));
        Assert.That((master.PlayerState.CurrentState, master.LastGuildRequester, this.Player.PlayerState.CurrentState), Is.EqualTo((PlayerState.GuildRequest, this.Player, PlayerState.EnteredWorld)));
        await AnswerRequestAsync(master, isAccepted).ConfigureAwait(false);
        Assert.That((master.PlayerState.CurrentState, master.LastGuildRequester), Is.EqualTo((PlayerState.EnteredWorld, (Player?)null)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { isAccepted ? "join Accepted" : "join Refused" }));
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(isAccepted ? [$"CreateGuildMemberAsync 9 {this.Player.SelectedCharacter!.Id} A NormalMember 3"] : Array.Empty<string>()));
        await AnswerRequestAsync(master, true).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), views.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>())));
    }

    /// <summary>When the guild server rejects adding the member (e.g. race loser or save failure), the player is not told they were accepted.</summary>
    /// <param name="alreadyInGuild">Whether the requester already has a guild status when the server rejects.</param>
    [TestCase(false, "join Refused")]
    [TestCase(true, "join AlreadyHaveGuild")]
    public async Task JoinRejectedByServerAsync(bool alreadyInGuild, string expected)
    {
        this.SetLevel(6);
        this.Servers.Answers["CreateGuildMemberAsync"] = _ =>
        {
            if (alreadyInGuild)
            {
                this.Player.GuildStatus = new(5, GuildPosition.NormalMember);
            }

            return false;
        };
        var (master, _) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var _ = master.ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        this.Views.TakeLog();
        this.Servers.TakeLog();
        await AnswerRequestAsync(master, true).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { expected }));
    }

    /// <summary>The reasons why nobody is asked, in this order.</summary>
    [Test]
    public async Task JoinFailsAsync()
    {
        var (master, views) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var _ = master.ConfigureAwait(false);
        master.GuildStatus = new(9, GuildPosition.AssistantMaster);
        this.Player.GuildStatus = new(4, GuildPosition.NormalMember);
        this.SetLevel(5);
        this.TakeAll();
        await this.RequestAsync(master).ConfigureAwait(false);
        this.SetLevel(6);
        await this.RequestAsync(master).ConfigureAwait(false);
        this.Player.GuildStatus = null;
        await this.RequestAsync(master).ConfigureAwait(false);
        master.GuildStatus = new(9, GuildPosition.GuildMaster);
        await new GuildRequestAction().RequestGuildAsync(this.Player, 0x7FFF).ConfigureAwait(false);
        await master.PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        await master.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("join")), Is.EqualTo(new[]
        {
            "join MinimumLevel6", "join AlreadyHaveGuild", "join NotTheGuildMaster", "join NotTheGuildMaster", "join GuildMasterOrRequesterIsBusy", "join GuildMasterOrRequesterIsBusy",
        }));
        Assert.That((views.TakeLog(), master.PlayerState.CurrentState, master.LastGuildRequester), Is.EqualTo((Array.Empty<string>(), PlayerState.EnteredWorld, (Player?)null)));
    }

    /// <summary>The dead can't ask.</summary>
    [Test]
    public async Task DeadAsync()
    {
        var (master, views) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var _ = master.ConfigureAwait(false);
        await this.KillAsync().ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);

        // What follows the death is shown by another thread, and it can be the one which also shows this answer.
        List<string> log = [];
        Assert.That(() => log = [.. log, .. this.Views.TakeLog().Where(x => x.StartsWith("join"))], Is.EqualTo(new[] { "join GuildMasterOrRequesterIsBusy" }).After(2000, 5));
        Assert.That(views.TakeLog().Where(x => x.StartsWith("may")), Is.Empty);
    }

    /// <summary>What has changed until the answer counts.</summary>
    [TestCase("other guild", "join AlreadyHaveGuild")]
    [TestCase("no master", "join NotTheGuildMaster")]
    [TestCase("left", null)]
    public async Task ChangedMeanwhileAsync(string change, string? expected)
    {
        var (master, _) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var end = master.ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        this.Views.TakeLog();
        switch (change)
        {
            case "other guild":
                this.Player.GuildStatus = new(5, GuildPosition.NormalMember);
                break;
            case "no master":
                master.GuildStatus = new(9, GuildPosition.NormalMember);
                break;
            default:
                await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
                this.Views.TakeLog();
                break;
        }

        this.Servers.TakeLog();
        await AnswerRequestAsync(master, true).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((expected is null ? Array.Empty<string>() : [expected], Array.Empty<string>())));
    }

    /// <summary>A guild master who dies or leaves can be asked again later, and a new character has no guild yet.</summary>
    [Test]
    public async Task ForgottenAsync()
    {
        var (master, views) = await this.EnterMasterAsync().ConfigureAwait(false);
        await using var _ = master.ConfigureAwait(false);
        await this.RequestAsync(master).ConfigureAwait(false);
        await master.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(() => (master.PlayerState.CurrentState, master.LastGuildRequester, master.GuildStatus?.GuildId), Is.EqualTo((PlayerState.Dead, (Player?)null, 9u)).After(2000, 5));
        views.TakeLog();
        await master.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(master.GuildStatus, Is.Null);
        master.GuildStatus = new(9, GuildPosition.GuildMaster);
        Assert.That(master.GuildStatus, Is.Null);
    }

    private static Task AnswerRequestAsync(Player master, bool accept) => new GuildRequestAnswerAction().AnswerRequestAsync(master, accept).AsTask();

    private void AddLimits(GuildLimitsConfiguration settings)
    {
        var plugIn = new GuildLimitsPlugIn { Configuration = settings };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IGuildCreatingPlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IGuildJoinRequestingPlugIn>(plugIn);
    }

    private void SetLevel(int level)
        => this.Player.Attributes!.AddElement(new SimpleElement(level - this.Player.Attributes[Stats.Level], AggregateType.AddRaw), Stats.Level);

    private Task CreateAsync(string name) => new GuildCreateAction().CreateGuildAsync(this.Player, name, this._emblem).AsTask();

    private Task ListMembersAsync() => new GuildListRequestAction().RequestGuildListAsync(this.Player).AsTask();

    private Task AnswerAsync(Answer answer) => new GuildMasterAnswerAction().ProcessAnswerAsync(this.Player, answer).AsTask();

    private Task KickAsync(string name, string code) => new GuildKickPlayerAction().KickPlayerAsync(this.Player, name, code).AsTask();

    private Task RequestAsync(Player master) => new GuildRequestAction().RequestGuildAsync(this.Player, master.Id).AsTask();

    private async Task<(Player Master, PlayerViews Views)> EnterMasterAsync()
    {
        var result = await this.EnterAsync("M").ConfigureAwait(false);
        result.Player.GuildStatus = new(9, GuildPosition.GuildMaster);
        this.TakeAll();
        result.Views.TakeLog();
        return result;
    }

    private void TakeAll()
    {
        this.Views.TakeLog();
        this.Servers.TakeLog();
    }

    private sealed class Rules : IGuildRules
    {
        public bool IsAllowed { get; init; } = true;

        public uint Castle { get; init; }

        public int MinimumLevelToCreate { get; init; } = 150;

        public ValueTask<bool> IsNameAllowedAsync(string name) => new(this.IsAllowed);

        public ValueTask<bool> OwnsCastleAsync(uint guildId) => new(this.Castle == guildId);
    }

    [Guid("0B1D0C5B-6A2F-4F0E-9D53-3B8C6E0D7A11")]
    [PlugIn]
    private sealed class Prevention : IGuildCreatingPlugIn, IGuildJoinRequestingPlugIn
    {
        public static List<string> Seen { get; } = [];

        public ValueTask GuildCreatingAsync(GuildCreatingArgs args)
        {
            Seen.Add($"{args.GuildName} by {args.Creator.Name}");
            args.Cancel = true;
            return default;
        }

        public ValueTask GuildJoinRequestingAsync(GuildJoinRequestingArgs args)
        {
            Seen.Add($"{args.Requester.Name} to {args.GuildMaster.Name}");
            args.Cancel = true;
            return default;
        }
    }
}
