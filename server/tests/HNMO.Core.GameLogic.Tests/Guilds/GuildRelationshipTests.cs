// <copyright file="GuildRelationshipTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Guilds;

using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Tests for the positions in a guild, alliances and hostility.</summary>
[TestFixture]
internal class GuildRelationshipTests : ActionTestBase
{
    private const GuildRelationshipType Alliance = GuildRelationshipType.Alliance;
    private const GuildRelationshipType Hostility = GuildRelationshipType.Hostility;
    private const GuildRelationshipRequestType Join = GuildRelationshipRequestType.Join;
    private const GuildRelationshipRequestType Leave = GuildRelationshipRequestType.Leave;

    private readonly GuildRelationshipChangeAction _action = new();
    private Player _other = null!;
    private PlayerViews _otherViews = null!;

    private OtherServers Servers => this.World.Servers;

    /// <summary>Makes two guild masters: A of the guild 4, and M of the guild 9.</summary>
    [SetUp]
    public async Task SetUpMastersAsync()
    {
        (this._other, this._otherViews) = await this.EnterAsync("M").ConfigureAwait(false);
        this.Player.GuildStatus = new(4, GuildPosition.GuildMaster);
        this._other.GuildStatus = new(9, GuildPosition.GuildMaster);
        this.Servers.Answers["GetGuildAsync"] = _ => new Guild();
        this.Servers.Answers["GetAllianceGuildsAsync"] = _ => ImmutableList<AllianceGuildEntry>.Empty;
        this.TakeAll();
    }

    /// <summary>Ends the other player.</summary>
    [TearDown]
    public async Task EndOtherAsync() => await this._other.DisposeAsync().ConfigureAwait(false);

    /// <summary>The guild master gives positions. The guild server knows the limits, which depend on the level.</summary>
    /// <param name="own">The own position.</param>
    /// <param name="name">The name of the member.</param>
    /// <param name="position">The new position.</param>
    /// <param name="isDone">Whether the guild server is asked.</param>
    [TestCase(GuildPosition.GuildMaster, "Member", GuildPosition.BattleMaster, true)]
    [TestCase(GuildPosition.GuildMaster, "Member", GuildPosition.AssistantMaster, true)]
    [TestCase(GuildPosition.GuildMaster, "Member", GuildPosition.NormalMember, true)]
    [TestCase(GuildPosition.GuildMaster, "Member", GuildPosition.GuildMaster, false)]
    [TestCase(GuildPosition.GuildMaster, "Member", GuildPosition.Undefined, false)]
    [TestCase(GuildPosition.GuildMaster, "a", GuildPosition.NormalMember, false)]
    [TestCase(GuildPosition.AssistantMaster, "Member", GuildPosition.NormalMember, false)]
    public async Task AssignAsync(GuildPosition own, string name, GuildPosition position, bool isDone)
    {
        this.Player.GuildStatus = new(4, own);
        this.Set(Stats.Level, 400);
        this.Set(Stats.MasterLevel, 23);
        await new GuildRoleAssignAction().AssignRoleAsync(this.Player, name, position).ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(isDone ? [$"ChangeGuildMemberPositionByNameAsync 4 Member {position} 423"] : Array.Empty<string>()));
    }

    /// <summary>After a yes the guild server changes the relation, and both see the same.</summary>
    /// <param name="type">The kind of relation.</param>
    /// <param name="request">Whether it begins.</param>
    /// <param name="call">What the guild server is told.</param>
    [TestCase(Alliance, Join, "CreateAllianceAsync 4 9")]
    [TestCase(Hostility, Join, "SetHostilityAsync 4 9 True")]
    [TestCase(Hostility, Leave, "SetHostilityAsync 4 9 False")]
    public async Task AcceptedAsync(GuildRelationshipType type, GuildRelationshipRequestType request, string call)
    {
        this.Servers.Answers["GetGuildRelationshipAsync"] = _ => GuildRelationship.Rival;
        this.Servers.Answers["CreateAllianceAsync"] = _ => AllianceCreationResult.Success;
        this.Servers.Answers["SetHostilityAsync"] = _ => true;
        await this.RequestAsync(type, request).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog()), Is.EqualTo((Array.Empty<string>(), new[] { $"{request} {type} with A?" })));
        this.Servers.TakeLog();
        await this.AnswerAsync(type, request, true).ConfigureAwait(false);
        var result = new[] { $"{request} {type} Success {this.Player.Id}" };
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((result, result, new[] { call })));
        await this.AnswerAsync(type, request, true).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>())));
    }

    /// <summary>For an alliance both guilds need enough members, but not to leave it, and not for hostility.</summary>
    /// <param name="type">The kind of relation.</param>
    /// <param name="request">Whether it begins.</param>
    /// <param name="own">The number of members of the own guild.</param>
    /// <param name="other">The number of members of the other guild.</param>
    /// <param name="minimum">The number which both need; <c>null</c> for the usual one.</param>
    /// <param name="isAsked">Whether the other guild master is asked.</param>
    [TestCase(Alliance, Join, 10, 10, null, true)]
    [TestCase(Alliance, Join, 9, 10, null, false)]
    [TestCase(Alliance, Join, 10, 9, null, false)]
    [TestCase(Alliance, Join, 3, 2, 3, false)]
    [TestCase(Alliance, Join, 0, 0, 0, true)]
    [TestCase(Alliance, Leave, 1, 1, null, true)]
    [TestCase(Hostility, Join, 1, 1, null, true)]
    public async Task MemberLimitAsync(GuildRelationshipType type, GuildRelationshipRequestType request, int own, int other, int? minimum, bool isAsked)
    {
        this.Servers.Answers["GetGuildListAsync"] = x => ImmutableList.CreateRange(Enumerable.Repeat(new GuildListEntry(), (uint)x[0]! == 4 ? own : other));
        var plugIn = new GuildLimitsPlugIn { Configuration = minimum is { } value ? new() { MinimumAllianceGuildMembers = value } : new() };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IGuildRelationshipChangingPlugIn>(plugIn);
        await this.RequestAsync(type, request).ConfigureAwait(false);
        Assert.That(this._otherViews.TakeLog(), Has.Length.EqualTo(isAsked ? 1 : 0));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(isAsked ? [] : new[] { $"BlueNormal: Both guilds need at least {minimum ?? 10} members for an alliance." }));
    }

    /// <summary>What the guild server says goes to both.</summary>
    /// <param name="answer">The answer of the guild server.</param>
    /// <param name="expected">What both see.</param>
    [TestCase(AllianceCreationResult.Failed, GuildRelationshipChangeResultType.Failed)]
    [TestCase(AllianceCreationResult.Error, GuildRelationshipChangeResultType.Failed)]
    [TestCase(AllianceCreationResult.MasterGuildNotFound, GuildRelationshipChangeResultType.GuildNotFound)]
    [TestCase(AllianceCreationResult.TargetGuildNotFound, GuildRelationshipChangeResultType.GuildNotFound)]
    [TestCase(AllianceCreationResult.GuildNotFoundInTargetContext, GuildRelationshipChangeResultType.GuildNotFound)]
    [TestCase(AllianceCreationResult.TargetGuildAlreadyInAlliance, GuildRelationshipChangeResultType.AlreadyInAlliance)]
    [TestCase(AllianceCreationResult.MaximumAllianceSizeReached, GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached)]
    public async Task FailedAllianceAsync(AllianceCreationResult answer, GuildRelationshipChangeResultType expected)
    {
        this.Servers.Answers["CreateAllianceAsync"] = _ => answer;
        await this.RequestAsync(Alliance, Join).ConfigureAwait(false);
        this._otherViews.TakeLog();
        await this.AnswerAsync(Alliance, Join, true).ConfigureAwait(false);
        var result = new[] { $"Join Alliance {expected} {this.Player.Id}" };
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog()), Is.EqualTo((result, result)));
    }

    /// <summary>A no goes only to the one who has asked. Answers to something else are ignored.</summary>
    [Test]
    public async Task RefusedAsync()
    {
        await this.RequestAsync(Hostility, Join).ConfigureAwait(false);
        this.TakeAll();
        await this.AnswerAsync(Alliance, Join, false).ConfigureAwait(false);
        await this.AnswerAsync(Hostility, Leave, false).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        await this.AnswerAsync(Hostility, Join, false).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog(), this.Servers.TakeLog()), Is.EqualTo((new[] { $"Join Hostility RequestCancelled {this._other.Id}" }, Array.Empty<string>(), Array.Empty<string>())));
    }

    /// <summary>The hostility fails if the guild server says so, or if somebody isn't guild master any more.</summary>
    /// <param name="isMaster">Whether the one who answers is still guild master.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FailedHostilityAsync(bool isMaster)
    {
        await this.RequestAsync(Hostility, Join).ConfigureAwait(false);
        this.TakeAll();
        this._other.GuildStatus = new(9, isMaster ? GuildPosition.GuildMaster : GuildPosition.NormalMember);
        await this.AnswerAsync(Hostility, Join, true).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Servers.TakeLog().Length), Is.EqualTo((new[] { $"Join Hostility Failed {this.Player.Id}" }, isMaster ? 1 : 0)));
    }

    /// <summary>The first reason counts.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="type">The kind of relation.</param>
    /// <param name="request">Whether it begins.</param>
    /// <param name="expected">The result; <c>null</c> if the other one is asked.</param>
    [TestCase("asked", Alliance, Join, GuildRelationshipChangeResultType.RequestCancelled)]
    [TestCase("no guild", Alliance, Join, GuildRelationshipChangeResultType.Failed)]
    [TestCase("no master", Alliance, Join, GuildRelationshipChangeResultType.NoAuthorization)]
    [TestCase("unknown guild", Alliance, Join, GuildRelationshipChangeResultType.GuildNotFound)]
    [TestCase("other without guild", Alliance, Join, GuildRelationshipChangeResultType.Failed)]
    [TestCase("other no master", Alliance, Join, GuildRelationshipChangeResultType.Failed)]
    [TestCase("same guild", Alliance, Join, GuildRelationshipChangeResultType.Failed)]
    [TestCase("own hostility", Hostility, Join, GuildRelationshipChangeResultType.AlreadyInHostility)]
    [TestCase("other hostility", Hostility, Join, GuildRelationshipChangeResultType.AlreadyInHostility)]
    [TestCase("own hostility", Alliance, Join, null)]
    [TestCase("not hostile", Hostility, Leave, GuildRelationshipChangeResultType.HostileGuildDoesNotExist)]
    [TestCase("other in alliance", Alliance, Join, GuildRelationshipChangeResultType.AlreadyInAlliance)]
    [TestCase("own in alliance", Alliance, Join, GuildRelationshipChangeResultType.NoAuthorization)]
    [TestCase("leads alliance", Alliance, Join, null)]
    [TestCase("full", Alliance, Join, GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached)]
    [TestCase("one place", Alliance, Join, null)]
    [TestCase("limit 1", Alliance, Join, GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached)]
    [TestCase("limit 2", Alliance, Join, null)]
    [TestCase("nothing", GuildRelationshipType.Undefined, Join, GuildRelationshipChangeResultType.Failed)]
    [TestCase("nothing", Alliance, GuildRelationshipRequestType.Disband, GuildRelationshipChangeResultType.Failed)]
    [TestCase("nothing", Hostility, GuildRelationshipRequestType.Undefined, GuildRelationshipChangeResultType.Failed)]
    public async Task ReasonAsync(string reason, GuildRelationshipType type, GuildRelationshipRequestType request, GuildRelationshipChangeResultType? expected)
    {
        var isLeading = reason is "leads alliance" or "full" or "one place";
        this.Player.GuildStatus = reason switch { "no guild" => null, "no master" => new(4, GuildPosition.AssistantMaster), _ => this.Player.GuildStatus };
        this._other.GuildStatus = reason switch { "other without guild" => null, "other no master" => new(9, GuildPosition.AssistantMaster), "same guild" => new(4, GuildPosition.GuildMaster), _ => this._other.GuildStatus };
        this.Servers.Answers["GetGuildAsync"] = args => reason == "unknown guild" ? null : new Guild
        {
            Hostility = reason == ((uint)args[0]! == 4 ? "own hostility" : "other hostility") ? new Guild() : null,
            AllianceGuild = ((uint)args[0]! == 9 ? reason == "other in alliance" : reason == "own in alliance" || isLeading) ? new Guild() : null,
        };
        this.Servers.Answers["GetPersistentAllianceMasterGuildIdAsync"] = _ => Guid.NewGuid();
        this.Servers.Answers["IsAllianceMasterAsync"] = _ => isLeading;
        this.Servers.Answers["GetAllianceGuildsAsync"] = _ => ImmutableList.CreateRange(Enumerable.Range(1, 3).Select(x => new AllianceGuildEntry((uint)x, "x", 1, default)));
        this.Set(Stats.MaximumAllianceSize, reason switch { "full" => 3, "one place" => 4, "limit 1" => 1, "limit 2" => 2, _ => 0 });
        if (reason == "asked")
        {
            await this._action.RequestAsync(this._other, this.Player.Id, type, request).ConfigureAwait(false);
        }

        this.TakeAll();
        await this.RequestAsync(type, request).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog()), Is.EqualTo(expected is { } result
            ? (new[] { $"{request} {type} {result} {this._other.Id}" }, Array.Empty<string>())
            : (Array.Empty<string>(), new[] { $"{request} {type} with A?" })));
    }

    /// <summary>Only somebody in sight can be asked, and only by one at a time. Who has left waits for no answer.</summary>
    [Test]
    public async Task BusyAsync()
    {
        await this._action.RequestAsync(this.Player, 0x7FFF, Alliance, Join).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"Join Alliance Failed {0x7FFF}" }));
        var (third, views) = await this.EnterAsync("T").ConfigureAwait(false);
        await using var gone = third.ConfigureAwait(false);
        third.GuildStatus = new(5, GuildPosition.GuildMaster);
        await this._action.RequestAsync(third, this._other.Id, Alliance, Join).ConfigureAwait(false);
        this.TakeAll();
        await this.RequestAsync(Alliance, Join).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog()), Is.EqualTo((new[] { $"Join Alliance RequestCancelled {this._other.Id}" }, Array.Empty<string>())));
        await third.RemoveFromGameAsync().ConfigureAwait(false);
        this.TakeAll();
        await this.AnswerAsync(Alliance, Join, true).ConfigureAwait(false);
        await this.RequestAsync(Alliance, Join).ConfigureAwait(false);
        Assert.That(this._otherViews.TakeLog(), Is.EqualTo(new[] { "Join Alliance with A?" }));
    }

    /// <summary>A plug-in can prevent the question, and shows the reason itself.</summary>
    [Test]
    public async Task PreventedAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IGuildRelationshipChangingPlugIn, Prevention>();
        await this.RequestAsync(Alliance, Join).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog()), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>())));
        Assert.That(Prevention.Last, Is.EqualTo("A M Alliance Join"));
    }

    /// <summary>A guild leaves the alliance by itself. Others are only removed by the one which leads it.</summary>
    /// <param name="situation">The situation.</param>
    /// <param name="name">The name of the guild; <c>null</c> for the own one.</param>
    /// <param name="expected">What the player sees.</param>
    /// <param name="removed">The guild which is removed.</param>
    [TestCase("member", null, "Leave Alliance True", 4)]
    [TestCase("member", "Lions", "Leave Alliance True", 4)]
    [TestCase("member", "Bears", "Leave Alliance NoAuthorization", null)]
    [TestCase("leader", "Bears", "Leave Alliance True", 9)]
    [TestCase("leader", "Other", "Leave Alliance False", null)]
    [TestCase("failure", null, "Leave Alliance False", 4)]
    [TestCase("no master", null, "Leave Alliance NoAuthorization", null)]
    [TestCase("no guild", null, "Leave Alliance False", null)]
    public async Task LeaveAsync(string situation, string? name, string expected, int? removed)
    {
        this.PrepareAlliance(situation);
        await this._action.RequestLeaveAllianceAsync(this.Player, name).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { expected }));
        Assert.That(this.Servers.TakeLog().Where(x => x.StartsWith("Remove")), Is.EqualTo(removed is null ? Array.Empty<string>() : [$"RemoveAllianceAsync {removed}"]));
    }

    /// <summary>Another guild master is asked for the end of an alliance, but a yes fails for both and nothing changes.</summary>
    [Test]
    public async Task AskOtherToLeaveAsync()
    {
        this.PrepareAlliance("leader");
        await this.RequestAsync(Alliance, Leave).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog()), Is.EqualTo((Array.Empty<string>(), new[] { "Leave Alliance with A?" })));
        this.Servers.TakeLog();
        await this.AnswerAsync(Alliance, Leave, true).ConfigureAwait(false);
        var expected = new[] { $"Leave Alliance Failed {this.Player.Id}" };
        Assert.That((this.Views.TakeLog(), this._otherViews.TakeLog()), Is.EqualTo((expected, expected)));
        Assert.That(this.Servers.TakeLog(), Has.None.Contains("AllianceAsync"));
    }

    /// <summary>With itself as the target the guild leaves without a question. Nothing else is possible with itself.</summary>
    /// <param name="situation">The situation.</param>
    /// <param name="type">The kind of relation.</param>
    /// <param name="request">Whether it begins or ends.</param>
    /// <param name="expected">What the player sees.</param>
    [TestCase("member", Alliance, Leave, "Leave Alliance True")]
    [TestCase("no master", Alliance, Leave, "Leave Alliance NoAuthorization")]
    [TestCase("member", Alliance, Join, "Join Alliance Failed")]
    [TestCase("member", Hostility, Leave, "Leave Hostility Failed")]
    public async Task SelfAsync(string situation, GuildRelationshipType type, GuildRelationshipRequestType request, string expected)
    {
        this.PrepareAlliance(situation);
        await this._action.RequestAsync(this.Player, this.Player.Id, type, request).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Single(), Does.StartWith(expected));
        Assert.That(this.Servers.TakeLog().Contains("RemoveAllianceAsync 4"), Is.EqualTo(expected.EndsWith("True", StringComparison.Ordinal)));
    }

    private void PrepareAlliance(string situation)
    {
        this.Player.GuildStatus = situation switch { "no guild" => null, "no master" => new(4, GuildPosition.NormalMember), _ => this.Player.GuildStatus };
        this.Servers.Answers["GetGuildIdByNameAsync"] = args => (string)args[0]! switch { "Lions" => 4u, "Bears" => 9u, _ => 0u };
        this.Servers.Answers["IsAllianceMasterAsync"] = _ => situation == "leader";
        this.Servers.Answers["GetAllianceGuildsAsync"] = _ => ImmutableList.Create(new AllianceGuildEntry(4, "Lions", 1, default), new AllianceGuildEntry(9, "Bears", 1, default));
        this.Servers.Answers["RemoveAllianceAsync"] = _ => situation != "failure";
        this.TakeAll();
    }

    private Task RequestAsync(GuildRelationshipType type, GuildRelationshipRequestType request) => this._action.RequestAsync(this.Player, this._other.Id, type, request).AsTask();

    private Task AnswerAsync(GuildRelationshipType type, GuildRelationshipRequestType request, bool isAccepted) => this._action.ProcessResponseAsync(this._other, type, request, isAccepted).AsTask();

    private void Set(AttributeDefinition attribute, float value)
        => this.Player.Attributes!.AddElement(new SimpleElement(value - this.Player.Attributes[attribute], AggregateType.AddRaw), attribute);

    private void TakeAll()
    {
        this.Views.TakeLog();
        this._otherViews.TakeLog();
        this.Servers.TakeLog();
    }

    [Guid("5C2B7F0E-3D41-4A6C-9E88-1F0A6B7C2D35")]
    [PlugIn]
    private sealed class Prevention : IGuildRelationshipChangingPlugIn
    {
        public static string? Last { get; private set; }

        public ValueTask GuildRelationshipChangingAsync(Player requester, Player target, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, CancelEventArgs args)
        {
            Last = $"{requester.Name} {target.Name} {relationshipType} {requestType}";
            args.Cancel = true;
            return default;
        }
    }
}
