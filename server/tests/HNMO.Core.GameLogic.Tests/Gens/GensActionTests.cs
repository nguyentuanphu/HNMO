// <copyright file="GensActionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Gens;

using System.Collections.Immutable;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Gens;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for joining and leaving the gens, for the rewards and the chat.</summary>
[TestFixture]
internal class GensActionTests : GensTestBase
{
    /// <summary>GGW-01, and that everybody sees it.</summary>
    /// <param name="npc">The NPC.</param>
    /// <param name="gens">Its gens.</param>
    [TestCase(543, GensType.Duprian)]
    [TestCase(544, GensType.Vanert)]
    public async Task JoinAsync(short npc, GensType gens)
    {
        var (_, views) = await this.EnterAsync("B").ConfigureAwait(false);
        await this.TalkToAsync(npc).ConfigureAwait(false);
        await this.Actions.JoinAsync(this.Player, gens).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"join {gens}: Success", $"gens {gens} 10 14 0", $"assign A {gens}" }));
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"assign A {gens}" }));
        var member = this.Stored.Single();
        Assert.That((member.CharacterId, member.Gens, member.Contribution, member.Rank, member.RankingPosition, member.JoinedAt), Is.EqualTo((this.Player.SelectedCharacter!.Id, gens, 10, (byte)14, 0, this.World.Clock.UtcNow)));
    }

    /// <summary>GGW-02, and everything else which prevents it.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">The answer.</param>
    [TestCase("level", GensJoinResult.LevelTooLow)]
    [TestCase("master", GensJoinResult.GuildMaster)]
    [TestCase("guild", GensJoinResult.GuildMember)]
    [TestCase("party", GensJoinResult.InParty)]
    [TestCase("member", GensJoinResult.AlreadyJoined)]
    [TestCase("npc", null)]
    [TestCase("no npc", null)]
    [TestCase("none", null)]
    [TestCase("off", null)]
    [TestCase("classic", null)]
    public async Task JoinFailsAsync(string reason, GensJoinResult? expected)
    {
        if (reason != "no npc")
        {
            await this.TalkToAsync(reason switch { "npc" => 543, "none" => 7, _ => 544 }).ConfigureAwait(false);
        }

        SetLevel(this.Player, reason == "level" ? 49 : 50);
        this.Player.GuildStatus = reason switch { "master" => new(4, GuildPosition.GuildMaster), "guild" => new(4, GuildPosition.NormalMember), _ => null };
        if (reason == "party")
        {
            var (other, _) = await this.EnterAsync("B").ConfigureAwait(false);
            Assert.That(this.World.PartyManager.CreateParty(this.Player, other), Is.Not.Null);
        }
        else if (reason == "member")
        {
            await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        }
        else if (reason == "off")
        {
            this.World.PlugInManager.DeactivatePlugIn<GensFeaturePlugIn>();
        }

        this.World.Realm = reason == "classic" ? RealmKind.Classic : this.World.Realm;
        this.Views.TakeLog();
        await this.Actions.JoinAsync(this.Player, reason == "none" ? GensType.None : GensType.Vanert).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(expected is null ? Array.Empty<string>() : [$"join Vanert: {expected}"]));
        Assert.That(this.Stored, Has.Count.EqualTo(reason == "member" ? 1 : 0));
    }

    /// <summary>Who has left keeps the entry, but begins anew. The host can let it wait.</summary>
    [Test]
    public async Task LeaveAndRejoinAsync()
    {
        this.Settings.RejoinWaitTime = TimeSpan.FromHours(1);
        await this.SetMemberAsync(this.Player, GensType.Duprian, 900, 13).ConfigureAwait(false);
        await this.TalkToAsync(543).ConfigureAwait(false);
        await this.Actions.LeaveAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "leave: Success", "gens None 0 0 0", "assign A None" }));
        var member = this.Stored.Single();
        Assert.That((member.Gens, member.Contribution, member.Rank, member.LeftAt), Is.EqualTo((GensType.None, 0, (byte)0, this.World.Clock.UtcNow)));

        this.World.Clock.Advance(3_599_000);
        await this.TalkToAsync(544).ConfigureAwait(false);
        await this.Actions.JoinAsync(this.Player, GensType.Vanert).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "join Vanert: LeftRecently" }));
        this.World.Clock.Advance(1_000);
        await this.Actions.JoinAsync(this.Player, GensType.Vanert).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog()[0], Is.EqualTo("join Vanert: Success"));
        Assert.That((this.Stored.Single().Id, this.Stored.Single().Contribution), Is.EqualTo((member.Id, 10)));
    }

    /// <summary>What prevents leaving.</summary>
    /// <param name="npc">The NPC.</param>
    /// <param name="isMember">Whether the player belongs to Duprian.</param>
    /// <param name="isMaster">Whether it's a guild master.</param>
    /// <param name="expected">The answer.</param>
    [TestCase(543, false, false, GensLeaveResult.NotJoined)]
    [TestCase(544, true, true, GensLeaveResult.DifferentGensNpc)]
    [TestCase(543, true, true, GensLeaveResult.GuildMaster)]
    [TestCase(7, true, false, null)]
    public async Task LeaveFailsAsync(short npc, bool isMember, bool isMaster, GensLeaveResult? expected)
    {
        if (isMember)
        {
            await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        }

        await this.TalkToAsync(npc).ConfigureAwait(false);
        this.Player.GuildStatus = isMaster ? new(4, GuildPosition.GuildMaster) : null;
        this.Views.TakeLog();
        await this.Actions.LeaveAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(expected is null ? Array.Empty<string>() : [$"leave: {expected}"]));
        Assert.That(this.Player.GensMember?.Gens, Is.EqualTo(isMember ? GensType.Duprian : (GensType?)null));
    }

    /// <summary>The own values, only if there are gens.</summary>
    [Test]
    public async Task InfoAsync()
    {
        await this.Actions.ShowInfoAsync(this.Player).ConfigureAwait(false);
        this.World.PlugInManager.DeactivatePlugIn<GensFeaturePlugIn>();
        await this.Actions.ShowInfoAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "gens none" }));
    }

    /// <summary>GGW-15 and GGW-16: once a month, in its first week.</summary>
    /// <param name="day">The day.</param>
    /// <param name="rank">The rank.</param>
    /// <param name="claimed">When the last reward was claimed.</param>
    /// <param name="npc">The NPC.</param>
    /// <param name="gens">For which gens the player asks.</param>
    /// <param name="expected">The answer.</param>
    [TestCase(7, 8, null, 543, GensType.Duprian, GensRewardResult.Success)]
    [TestCase(1, 7, "2026-02-28", 543, GensType.Duprian, GensRewardResult.Success)]
    [TestCase(1, 7, "2025-03-01", 543, GensType.Duprian, GensRewardResult.Success)]
    [TestCase(7, 8, "2026-03-01", 543, GensType.Duprian, GensRewardResult.AlreadyClaimed)]
    [TestCase(8, 8, null, 543, GensType.Duprian, GensRewardResult.OutsideRewardPeriod)]
    [TestCase(7, 9, null, 543, GensType.Duprian, GensRewardResult.NotEligible)]
    [TestCase(7, 6, null, 543, GensType.Duprian, GensRewardResult.NotEligible)]
    [TestCase(7, 1, null, 543, GensType.Duprian, GensRewardResult.InventoryFull)]
    [TestCase(7, 8, null, 544, GensType.Duprian, GensRewardResult.DifferentGensNpc)]
    [TestCase(7, 8, null, 543, GensType.Vanert, GensRewardResult.DifferentGensNpc)]
    [TestCase(7, 0, null, 543, GensType.Duprian, GensRewardResult.NotJoined)]
    [TestCase(7, 8, null, 7, GensType.Duprian, null)]
    public async Task RewardAsync(int day, int rank, string? claimed, short npc, GensType gens, GensRewardResult? expected)
    {
        var now = new DateTime(2026, 3, day, 23, 59, 0, DateTimeKind.Utc);
        this.World.Clock.Advance((now - this.World.Clock.UtcNow).TotalMilliseconds);
        foreach (short number in new[] { 141, 144 })
        {
            var kind = this.Kind();
            (kind.Group, kind.Number) = (14, number);
            this.World.Configuration.Items.Add(kind);
        }

        this.Settings.Rewards.First(x => x.Rank == 1).Count = 500;
        if (rank > 0)
        {
            await this.SetMemberAsync(this.Player, GensType.Duprian, 10_000, (byte)rank).ConfigureAwait(false);
            var last = claimed is null ? (DateTime?)null : DateTime.SpecifyKind(DateTime.Parse(claimed, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);
            await GensRegister.Get(this.World).ChangeAsync(this.Player, x => x.RewardClaimedAt = last).ConfigureAwait(false);
        }

        await this.TalkToAsync(npc).ConfigureAwait(false);
        await this.Actions.RequestRewardAsync(this.Player, gens).ConfigureAwait(false);
        var count = expected == GensRewardResult.Success ? rank == 8 ? 3 : 5 : 0;
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("reward")), Is.EqualTo(expected is null ? Array.Empty<string>() : [$"reward: {expected}"]));
        Assert.That(this.Player.Inventory!.Items.Count(x => x.Definition is { Group: 14, Number: 144 }), Is.EqualTo(count));
        if (count > 0)
        {
            Assert.That(this.Stored.Single().RewardClaimedAt, Is.EqualTo(this.World.Clock.UtcNow));
            await this.Actions.RequestRewardAsync(this.Player, gens).ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "reward: AlreadyClaimed" }));
        }
    }

    /// <summary>A quest can also let somebody join, under the same conditions.</summary>
    [Test]
    public async Task QuestAsync()
    {
        SetLevel(this.Player, 49);
        await QuestRules.Instance.JoinFamilyAsync(this.Player, GensType.Vanert).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog().Length, this.Player.GensMember), Is.EqualTo((0, (GensMember?)null)));
        Assert.That(this.World.Logger.Errors, Is.EqualTo(new Exception?[] { null }));
        this.World.Logger.Errors.Clear();
        SetLevel(this.Player, 50);
        await QuestRules.Instance.JoinFamilyAsync(this.Player, GensType.Vanert).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "gens Vanert 10 14 0", "assign A Vanert" }));
    }

    /// <summary>Only members of the same gens see the message, wherever they are.</summary>
    [Test]
    public async Task ChatAsync()
    {
        var (friend, friendViews) = await this.EnterMemberAsync(GensType.Duprian).ConfigureAwait(false);
        var (_, rivalViews) = await this.EnterMemberAsync(GensType.Vanert).ConfigureAwait(false);
        var chat = new ChatMessageAction();
        friendViews.TakeLog();
        await chat.ChatMessageAsync(this.Player, "A", "$hello", false).ConfigureAwait(false);
        Assert.That(friendViews.TakeLog(), Is.Empty);
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        await chat.ChatMessageAsync(this.Player, "A", "$hello", false).ConfigureAwait(false);
        Assert.That(friendViews.TakeLog(), Is.EqualTo(new[] { "Gens A: $hello" }));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "Gens A: $hello" }));
        this.World.PlugInManager.DeactivatePlugIn<GensFeaturePlugIn>();
        await chat.ChatMessageAsync(friend, "B", "$hello", false).ConfigureAwait(false);
        Assert.That((rivalViews.TakeLog().Length, friendViews.TakeLog().Length), Is.EqualTo((0, 0)));
    }
}
