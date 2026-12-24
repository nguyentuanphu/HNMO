// <copyright file="GensPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Gens;

using System.ComponentModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the battle zone, the ranking and the rules between the gens.</summary>
[TestFixture]
internal class GensPlugInTests : GensTestBase
{
    private readonly GensBattleZonePlugIn _battleZone = new();
    private readonly GensRelationshipRulesPlugIn _rules = new();

    /// <summary>The kills of the same victim: GGW-07 to GGW-10.</summary>
    [Test]
    public async Task KillsAsync()
    {
        await this.SetMemberAsync(this.Player, GensType.Duprian, 10).ConfigureAwait(false);
        var (victim, views) = await this.EnterMemberAsync(GensType.Vanert, 11).ConfigureAwait(false);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensContributionGainedFormat, 5)], 15, 8, 3).ConfigureAwait(false);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensContributionGainedFormat, 5)], 20, 5, 3).ConfigureAwait(false);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensKillAbuseWarningFormat, "B", 3, 6), Format(PlayerMessage.GensContributionGainedFormat, 5)], 25, 2, 3).ConfigureAwait(false);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensKillAbuseWarningFormat, "B", 4, 6), Format(PlayerMessage.GensContributionGainedFormat, 5)], 30, 0, 2).ConfigureAwait(false);

        // Without a contribution there is nothing to win, but the kill is counted.
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensKillAbuseWarningFormat, "B", 5, 6)], 30, 0, 0).ConfigureAwait(false);
        victim.GensMember!.Contribution = 50;
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensKillAbuseLimitFormat, "B")], 30, 50, 0).ConfigureAwait(false);

        // Each kill makes the time longer.
        this.World.Clock.Advance(3_599_000);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensKillAbuseLimitFormat, "B")], 30, 50, 0).ConfigureAwait(false);
        this.World.Clock.Advance(3_600_000);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensKillAbuseLimitFormat, "B")], 30, 50, 0).ConfigureAwait(false);
        Assert.That(this.Read<GensAbuse>().Single().KillCount, Is.EqualTo(8), "Exactly 60 minutes aren't enough.");
        this.World.Clock.Advance(3_601_000);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, [Format(PlayerMessage.GensContributionGainedFormat, 5)], 35, 47, 3).ConfigureAwait(false);
        var entry = this.Read<GensAbuse>().Single();
        Assert.That((entry.KillerId, entry.VictimId, entry.KillCount, entry.LastKillAt), Is.EqualTo((this.Player.SelectedCharacter!.Id, victim.SelectedCharacter!.Id, 1, this.World.Clock.UtcNow)));
    }

    /// <summary>The levels and the ranks count.</summary>
    [Test]
    public async Task KillOfBetterRankAsync()
    {
        await this.SetMemberAsync(this.Player, GensType.Duprian, 10, 8).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(GensType.Vanert, 100, 6).ConfigureAwait(false);
        SetLevel(victim, 101);
        await this.KillAsync(victim).ConfigureAwait(false);
        Assert.That((this.Player.GensMember!.Contribution, victim.GensMember!.Contribution, this.Player.GensMember.Rank), Is.EqualTo((21, 97, (byte)14)));
    }

    /// <summary>Which kills don't count at all.</summary>
    /// <param name="reason">The reason.</param>
    [TestCase("same")]
    [TestCase("killer")]
    [TestCase("victim")]
    [TestCase("map")]
    [TestCase("off")]
    [TestCase("monster")]
    public async Task KillDoesNotCountAsync(string reason)
    {
        if (reason != "killer")
        {
            await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        }

        var (victim, views) = reason == "victim"
            ? await this.EnterAsync("B").ConfigureAwait(false)
            : await this.EnterMemberAsync(reason == "same" ? GensType.Duprian : GensType.Vanert).ConfigureAwait(false);
        if (reason == "map")
        {
            this.Settings.BattleZoneMapNumbers = [9];
        }
        else if (reason == "off")
        {
            this.World.PlugInManager.DeactivatePlugIn<GensFeaturePlugIn>();
        }

        this.Views.TakeLog();
        await this._battleZone.AttackableGotKilledAsync(victim, reason == "monster" ? TestCombatant.Monster() : this.Player).ConfigureAwait(false);
        Assert.That((this.Read<GensAbuse>().Count, this.Views.TakeLog().Length, views.TakeLog().Length), Is.EqualTo((0, 0, 0)));
    }

    /// <summary>Kills between the gens have no penalty in the battle zone.</summary>
    /// <param name="gens">The gens of the victim.</param>
    /// <param name="isBattleZone">Whether the map is one.</param>
    /// <param name="isFree">Whether there is no penalty.</param>
    [TestCase(GensType.Vanert, true, true)]
    [TestCase(GensType.Vanert, false, false)]
    [TestCase(GensType.Duprian, true, false)]
    public async Task PenaltyAsync(GensType gens, bool isBattleZone, bool isFree)
    {
        this.Settings.BattleZoneMapNumbers = isBattleZone ? this.Settings.BattleZoneMapNumbers : [9];
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(gens).ConfigureAwait(false);
        await victim.TakeHitAsync(new(new HitInfo(500, 0, default)), this.Player).ConfigureAwait(false);
        Assert.That((victim.IsAlive, this.Player.SelectedCharacter!.PlayerKillCount), Is.EqualTo((false, isFree ? 0 : 1)));
    }

    /// <summary>Only members can warp into the battle zone: GGW-17.</summary>
    [Test]
    public async Task EnterBattleZoneAsync()
    {
        this.Settings.BattleZoneMapNumbers = [this.World.SecondMap.Definition.Number];
        this.World.PlugInManager.RegisterPlugIn<IWarpGateEnteringPlugIn, GensBattleZonePlugIn>();
        var warp = new Model.WarpInfo { Id = Guid.NewGuid(), Gate = PlayerWorld.Gate(this.World.SecondMap, 5, 5, 5, 5) };
        await new WarpAction().WarpToAsync(this.Player, warp).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {PlayerMessage.GensBattleZoneMembersOnly}" }));
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        await new WarpAction().WarpToAsync(this.Player, warp).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog().Contains("map"), this.Player.CurrentMap), Is.EqualTo((true, (GameMap?)null)));

        var first = new WarpGateEnteringArgs(this.Player, PlayerWorld.Gate(this.World.FirstMap, 5, 5, 5, 5));
        this.Player.GensMember = null;
        await this._battleZone.WarpGateEnteringAsync(first).ConfigureAwait(false);
        Assert.That(first.Cancel, Is.False);
    }

    /// <summary>Who comes to the battle zone leaves its party: GGW-17.</summary>
    /// <param name="isBattleZone">Whether the map is one.</param>
    /// <param name="isAllowed">Whether the host allows parties there.</param>
    /// <param name="leaves">Whether the player leaves its party.</param>
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    public async Task PartyInBattleZoneAsync(bool isBattleZone, bool isAllowed, bool leaves)
    {
        this.Settings.AllowPartyInBattleZone = isAllowed;
        this.Settings.BattleZoneMapNumbers = isBattleZone ? this.Settings.BattleZoneMapNumbers : [9];
        var (other, _) = await this.EnterAsync("B").ConfigureAwait(false);
        var (third, _) = await this.EnterAsync("C").ConfigureAwait(false);
        var party = this.World.PartyManager.CreateParty(this.Player, other)!;
        Assert.That(party.Add(third), Is.True);
        this.Views.TakeLog();
        await this._battleZone.ObjectAddedToMapAsync(this.World.FirstMap, this.Player).ConfigureAwait(false);
        Assert.That((this.Player.Party is null, other.Party), Is.EqualTo((leaves, party)));
        Assert.That(this.Views.TakeLog().Contains($"BlueNormal: {PlayerMessage.GensPartyLeftInBattleZone}"), Is.EqualTo(leaves));
        await this._battleZone.ObjectAddedToMapAsync(this.World.FirstMap, this.Npc(default)).ConfigureAwait(false);
    }

    /// <summary>GGW-18, and parties in the battle zone.</summary>
    /// <param name="first">The gens of the one who asks.</param>
    /// <param name="second">The gens of the other one.</param>
    /// <param name="setting">What the host has chosen.</param>
    /// <param name="message">The message, if there is no party.</param>
    [TestCase(GensType.Duprian, GensType.Vanert, "", nameof(PlayerMessage.GensNoPartyWithOtherGens))]
    [TestCase(GensType.Duprian, GensType.Vanert, "mixed", null)]
    [TestCase(GensType.Duprian, GensType.Duprian, "", null)]
    [TestCase(GensType.None, GensType.Vanert, "", null)]
    [TestCase(GensType.Duprian, GensType.None, "", null)]
    [TestCase(GensType.Duprian, GensType.Duprian, "zone", nameof(PlayerMessage.GensNoPartyInBattleZone))]
    [TestCase(GensType.Duprian, GensType.Duprian, "zone allowed", null)]
    [TestCase(GensType.Duprian, GensType.Vanert, "off", null)]
    public async Task PartyAsync(GensType first, GensType second, string setting, string? message)
    {
        var (other, views) = await this.EnterAsync("B").ConfigureAwait(false);
        (this.Player.GensMember, other.GensMember) = (new() { Gens = first }, new() { Gens = second });
        this.Settings.AllowPartyWithOtherGens = setting == "mixed";
        this.Settings.AllowPartyInBattleZone = setting == "zone allowed";
        this.Settings.BattleZoneMapNumbers = setting.StartsWith("zone") ? this.Settings.BattleZoneMapNumbers : [9];
        if (setting == "off")
        {
            this.World.PlugInManager.DeactivatePlugIn<GensFeaturePlugIn>();
        }

        this.Views.TakeLog();
        views.TakeLog();
        var args = new PartyRequestingArgs(this.Player, other);
        await this._rules.PartyRequestingAsync(args).ConfigureAwait(false);
        Assert.That(args.Cancel, Is.EqualTo(message is not null));
        string[] expected = message is null ? [] : [$"BlueNormal: {Text(message)}"];
        Assert.That((this.Views.TakeLog(), views.TakeLog()), Is.EqualTo((expected, expected)));

        var cancelled = new PartyRequestingArgs(this.Player, other) { Cancel = true };
        await this._rules.PartyRequestingAsync(cancelled).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>The gens of each member of the party count, also of one who has lost the connection. It's checked again at the answer.</summary>
    /// <param name="isLeaving">Whether the member loses the connection.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PartyMembersAsync(bool isLeaving)
    {
        this.World.PlugInManager.RegisterPlugIn<IPartyRequestingPlugIn, GensRelationshipRulesPlugIn>();
        this.Settings.BattleZoneMapNumbers = [9];
        var (member, _) = await this.EnterMemberAsync(GensType.Duprian).ConfigureAwait(false);
        var (rival, views) = await this.EnterMemberAsync(GensType.Vanert).ConfigureAwait(false);
        var gens = rival.GensMember;
        var party = this.World.PartyManager.CreateParty(this.Player, member)!;
        if (isLeaving)
        {
            await member.DisposeAsync().ConfigureAwait(false);
            Assert.That(party.PartyList[1], Is.InstanceOf<OfflinePartyMember>());
        }

        views.TakeLog();
        await new PartyRequestAction().HandlePartyRequestAsync(this.Player, rival).ConfigureAwait(false);
        Assert.That((rival.LastPartyRequester, views.TakeLog().Single()), Is.EqualTo(((Player?)null, $"BlueNormal: {PlayerMessage.GensNoPartyWithOtherGens}")));

        rival.GensMember = null;
        await new PartyRequestAction().HandlePartyRequestAsync(this.Player, rival).ConfigureAwait(false);
        Assert.That(rival.LastPartyRequester, Is.EqualTo(this.Player));
        rival.GensMember = gens;
        await new PartyResponseAction().HandleResponseAsync(rival, true).ConfigureAwait(false);
        Assert.That((rival.Party, party.PartyList.Count), Is.EqualTo(((Party?)null, 2)));

        rival.GensMember = null;
        await new PartyRequestAction().HandlePartyRequestAsync(this.Player, rival).ConfigureAwait(false);
        await new PartyResponseAction().HandleResponseAsync(rival, true).ConfigureAwait(false);
        Assert.That(rival.Party, Is.EqualTo(party));
        rival.GensMember = gens;
    }

    /// <summary>The rank follows each change of the contribution, with the last place. Both players and those who see them are told.</summary>
    [Test]
    public async Task RankAfterKillAsync()
    {
        await this.SetMemberAsync(this.Player, GensType.Duprian, 9_996, 10).ConfigureAwait(false);
        this.Player.GensMember!.RankingPosition = 4;
        var (victim, views) = await this.EnterMemberAsync(GensType.Vanert, 501, 13).ConfigureAwait(false);
        await this.KillAsync(victim).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EquivalentTo(new[] { "gens Duprian 10001 2 4", "assign B Vanert", Format(PlayerMessage.GensContributionGainedFormat, 5) }));
        Assert.That(views.TakeLog(), Is.EquivalentTo(new[] { "gens Vanert 498 14 0", "assign A Duprian", Format(PlayerMessage.GensContributionLostFormat, 3) }));
    }

    /// <summary>A victim with less than the host wants gives nothing, but still loses.</summary>
    /// <param name="contribution">The contribution of the victim.</param>
    /// <param name="gain">What the killer gets.</param>
    [TestCase(49, 0)]
    [TestCase(50, 5)]
    public async Task MinimumVictimContributionAsync(int contribution, int gain)
    {
        this.Settings.MinimumVictimContribution = 50;
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        var (victim, views) = await this.EnterMemberAsync(GensType.Vanert, contribution).ConfigureAwait(false);
        await this.KillAsync(victim).ConfigureAwait(false);
        await this.ExpectAsync(views, gain == 0 ? [] : [Format(PlayerMessage.GensContributionGainedFormat, gain)], 100 + gain, contribution - 3, 3).ConfigureAwait(false);
    }

    /// <summary>The kill of a pet or a summoned monster counts for its owner. In a duel, or from another map, nothing is counted.</summary>
    /// <param name="kind">What is special.</param>
    [TestCase("pet")]
    [TestCase("duel")]
    [TestCase("map")]
    public async Task KillerAsync(string kind)
    {
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(GensType.Vanert).ConfigureAwait(false);
        if (kind == "duel")
        {
            var (other, _) = await this.EnterAsync("C").ConfigureAwait(false);
            await this.StartDuelAsync(other).ConfigureAwait(false);
        }
        else if (kind == "map")
        {
            Assert.That(await this.Player.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 5, 5, 5, 5)).ConfigureAwait(false), Is.True);
        }
        else
        {
            // It's enough that the killer has an owner.
        }

        await this._battleZone.AttackableGotKilledAsync(victim, kind == "pet" ? TestCombatant.Pet(this.Player) : this.Player).ConfigureAwait(false);
        Assert.That((this.Read<GensAbuse>().Count, this.Player.GensMember!.Contribution), Is.EqualTo(kind == "pet" ? (1, 105) : (0, 100)));
    }

    /// <summary>The save of a kill has everything. A refused kill waits for the next save.</summary>
    [Test]
    public async Task KillSavesAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        SetLevel(this.Player, 50);
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(GensType.Vanert).ConfigureAwait(false);
        this.Settings.AbuseLimitKillCount = 3;
        List<string> saves = [];
        provider.Saving = () => saves.Add($"{this.Read<GensAbuse>().Single().KillCount} {this.Player.GensMember!.Contribution} {victim.GensMember!.Contribution}");
        for (var i = 0; i < 4; i++)
        {
            await this.KillAsync(victim).ConfigureAwait(false);
        }

        Assert.That(saves.Distinct(), Is.EqualTo(new[] { "1 100 100", "1 100 97", "1 105 97", "2 105 94", "2 110 94" }));
        Assert.That(this.Read<GensAbuse>().Single().KillCount, Is.EqualTo(4));
        provider.Saving = null;
    }

    /// <summary>The kill, the victim and the killer are each saved once, even if the killer gets nothing.</summary>
    /// <param name="minimum">What the host wants the victim to have.</param>
    /// <param name="contribution">The contribution of the killer after it.</param>
    [TestCase(0, 105)]
    [TestCase(1_000, 100)]
    public async Task KillIsSavedOnceAsync(int minimum, int contribution)
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        SetLevel(this.Player, 50);
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(GensType.Vanert).ConfigureAwait(false);
        this.Settings.MinimumVictimContribution = minimum;
        List<int> saves = [];
        provider.Saving = () => saves.Add(victim.GensMember!.Contribution);
        await this.KillAsync(victim).ConfigureAwait(false);
        provider.Saving = null;
        Assert.That(saves, Is.EqualTo(new[] { 100, 97, 97 }));
        Assert.That(this.Player.GensMember!.Contribution, Is.EqualTo(contribution));
    }

    /// <summary>The ranking and the forgotten kills are both saved. It isn't valid if they can't be.</summary>
    /// <param name="isFailing">Whether nothing can be saved.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task RankingIsSavedAsync(bool isFailing)
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        SetLevel(this.Player, 50);
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        var ranking = GensRanking.Get(this.World);
        ranking.MakeDue();
        var saves = 0;
        (provider.HasTypedContexts, provider.Saving, provider.IsFailing) = (true, () => saves++, isFailing);
        await ranking.RunIfDueAsync(this.World, this.Settings).ConfigureAwait(false);
        (provider.Saving, provider.IsFailing) = (null, false);
        Assert.That((saves, ranking.Places is null, this.World.Logger.Errors.Count), Is.EqualTo(isFailing ? (1, true, 1) : (2, false, 0)));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>An entry which the ranking has deleted isn't used again.</summary>
    [Test]
    public async Task DeletedKillsAsync()
    {
        await this.SetMemberAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(GensType.Vanert).ConfigureAwait(false);
        await this.KillAsync(victim).ConfigureAwait(false);
        var first = this.Read<GensAbuse>().Single();
        this.World.Clock.Advance(TimeSpan.FromHours(3).TotalMilliseconds);
        await GensRanking.Get(this.World).RunIfDueAsync(this.World, this.Settings).ConfigureAwait(false);
        Assert.That(this.Read<GensAbuse>(), Is.Empty);
        await this.KillAsync(victim).ConfigureAwait(false);
        var second = this.Read<GensAbuse>().Single();
        Assert.That((second.Id == first.Id, second.KillCount), Is.EqualTo((false, 1)));
    }

    /// <summary>Two members who kill each other at the same moment don't wait for each other.</summary>
    [Test]
    public async Task KillEachOtherAsync()
    {
        await this.SetMemberAsync(this.Player, GensType.Duprian, 1_000).ConfigureAwait(false);
        var (rival, _) = await this.EnterMemberAsync(GensType.Vanert, 1_000).ConfigureAwait(false);
        this.Settings.AbuseLimitKillCount = 1_000;
        var all = Enumerable.Range(0, 20).Select(i => Task.Run(() => (i % 2 == 0 ? GensRegister.CountKillAsync(this.Player, rival) : GensRegister.CountKillAsync(rival, this.Player)).AsTask()));
        await Task.WhenAll(all).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        Assert.That(this.Read<GensAbuse>().Select(x => x.KillCount), Is.EqualTo(new[] { 10, 10 }));
        Assert.That(this.Player.GensMember!.Contribution + rival.GensMember!.Contribution, Is.GreaterThan(2_000));
    }

    /// <summary>The rules for guilds, only if the host wants them.</summary>
    /// <param name="own">The gens of the player.</param>
    /// <param name="other">The gens of the other one.</param>
    /// <param name="create">Whether the player can found a guild.</param>
    /// <param name="join">The answer when it wants to join the guild of the other one.</param>
    /// <param name="alliance">The answer when it wants an alliance.</param>
    [TestCase(GensType.None, GensType.None, false, "GuildMasterNotInGens", "AllianceMasterNotInGens")]
    [TestCase(GensType.None, GensType.Vanert, false, "NotInGensOfGuildMaster", "AllianceMasterNotInGens")]
    [TestCase(GensType.Duprian, GensType.None, true, "GuildMasterNotInGens", "GuildMasterNotInGens")]
    [TestCase(GensType.Duprian, GensType.Vanert, true, "GuildMasterInDifferentGens", "DifferentGens")]
    [TestCase(GensType.Duprian, GensType.Duprian, true, null, null)]
    public async Task GuildsAsync(GensType own, GensType other, bool create, string? join, string? alliance)
    {
        var (master, _) = await this.EnterAsync("B").ConfigureAwait(false);
        (this.Player.GensMember, master.GensMember) = (new() { Gens = own }, new() { Gens = other });
        this.Views.TakeLog();
        foreach (var isLimited in new[] { false, true })
        {
            (this.Settings.GuildRequiresGens, this.Settings.AllianceRequiresSameGens) = (isLimited, isLimited);
            var creating = new GuildCreatingArgs(this.Player, "Lions");
            await this._rules.GuildCreatingAsync(creating).ConfigureAwait(false);
            Assert.That(creating.Cancel, Is.EqualTo(isLimited && !create));
            Assert.That(this.Views.TakeLog(), Is.EqualTo(creating.Cancel ? [$"BlueNormal: {PlayerMessage.GensRequiredToCreateGuild}"] : Array.Empty<string>()));

            var joining = new GuildJoinRequestingArgs(this.Player, master);
            await this._rules.GuildJoinRequestingAsync(joining).ConfigureAwait(false);
            this.ExpectRefusal(joining, isLimited ? join : null);

            foreach (var type in new[] { GuildRelationshipType.Alliance, GuildRelationshipType.Hostility })
            {
                foreach (var request in new[] { GuildRelationshipRequestType.Join, GuildRelationshipRequestType.Leave })
                {
                    var args = new CancelEventArgs();
                    await this._rules.GuildRelationshipChangingAsync(this.Player, master, type, request, args).ConfigureAwait(false);
                    this.ExpectRefusal(args, isLimited && (type, request) == (GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join) ? alliance : null);
                }
            }
        }
    }

    /// <summary>Who comes into the world gets its gens from the storage. The others see it with the character, or afterwards.</summary>
    [Test]
    public async Task LoadAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IPlayerStateChangedPlugIn, GensMembershipPlugIn>();
        var (member, _) = await this.EnterMemberAsync(GensType.Vanert, 700, 13).ConfigureAwait(false);
        var character = member.SelectedCharacter!;
        await member.DisposeAsync().ConfigureAwait(false);
        this.Views.TakeLog();
        var (player, views) = await this.World.LogInAsync().ConfigureAwait(false);
        await player.EnterWorldAsync(character).ConfigureAwait(false);
        Assert.That(() => player.GensMember, Is.Not.Null.After(2000, 10));
        views.TakeLog();
        await new GensMembershipPlugIn().ObjectAddedToMapAsync(this.World.FirstMap, player).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "gens Vanert 700 13 0" }));
        Assert.That((player.GensMember!.Gens, player.GensMember.Contribution), Is.EqualTo((GensType.Vanert, 700)));
        this.Views.TakeLog();
        await GensRegister.LoadAsync(player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "assign B Vanert" }));
        await new GensMembershipPlugIn().PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(player.GensMember, Is.Null);

        // Without the entry in the player, the stored one is still found.
        Assert.That(await GensRegister.JoinAsync(player, GensType.Duprian).ConfigureAwait(false), Is.EqualTo(HNMO.GameLogic.Views.Gens.GensJoinResult.AlreadyJoined));
        await player.DisposeAsync().ConfigureAwait(false);

        var (stranger, strangerViews) = await this.EnterAsync("C").ConfigureAwait(false);
        Assert.That((stranger.GensMember, strangerViews.TakeLog().Length), Is.EqualTo(((GensMember?)null, 0)));
    }

    /// <summary>GGW-14: the places in both rankings. Old kills are forgotten.</summary>
    [Test]
    public async Task RankingAsync()
    {
        await this.SetMemberAsync(this.Player, GensType.Duprian, 12_000).ConfigureAwait(false);
        this.World.Clock.Advance(1_000);
        var (later, _) = await this.EnterMemberAsync(GensType.Duprian, 12_000).ConfigureAwait(false);
        var (low, _) = await this.EnterMemberAsync(GensType.Duprian, 600).ConfigureAwait(false);
        var (rival, _) = await this.EnterMemberAsync(GensType.Vanert, 10_000).ConfigureAwait(false);
        var (former, _) = await this.EnterMemberAsync(GensType.Vanert, 20_000).ConfigureAwait(false);
        former.GensMember!.Gens = GensType.None;
        await this.KillAsync(rival).ConfigureAwait(false);
        rival.GensMember!.Contribution = 10_000;
        this.World.Clock.Advance(3_599_000);
        this.Views.TakeLog();
        await this.MakeRankingAsync().ConfigureAwait(false);
        Assert.That(new[] { this.Player, later, low, rival, former }.Select(x => (x.GensMember!.RankingPosition, (int)x.GensMember.Rank)), Is.EqualTo(new[] { (1, 1), (2, 2), (3, 13), (1, 1), (0, 14) }));
        Assert.That(this.Stored.Select(x => (x.RankingPosition, (int)x.Rank)), Is.EquivalentTo(new[] { (1, 1), (2, 2), (3, 13), (1, 1), (0, 14) }));
        Assert.That(this.Views.TakeLog()[0], Is.EqualTo("gens Duprian 12005 1 1"));
        this.World.Clock.Advance(1_000);
        await this.MakeRankingAsync().ConfigureAwait(false);
        Assert.That(this.Read<GensAbuse>(), Has.Count.EqualTo(1));
        this.World.Clock.Advance(1);
        await this.MakeRankingAsync().ConfigureAwait(false);
        Assert.That(this.Read<GensAbuse>(), Is.Empty);
    }

    private static string Format(string format, params object[] values) => $"BlueNormal: {string.Format(System.Globalization.CultureInfo.InvariantCulture, format, values)}";

    private static string Text(string name) => (string)typeof(PlayerMessage).GetProperty(name)!.GetValue(null)!;

    private async Task KillAsync(Player victim)
    {
        await this._battleZone.AttackableGotKilledAsync(victim, this.Player).ConfigureAwait(false);
    }

    private Task ExpectAsync(PlayerViews victimViews, string[] messages, int contribution, int victimContribution, int loss)
    {
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("Blue")), Is.EqualTo(messages));
        Assert.That(victimViews.TakeLog().Where(x => x.StartsWith("Blue")), Is.EqualTo(loss > 0 ? [Format(PlayerMessage.GensContributionLostFormat, loss)] : Array.Empty<string>()));
        Assert.That(this.Stored.OrderBy(x => x.Gens).Select(x => x.Contribution), Is.EqualTo(new[] { contribution, victimContribution }));
        Assert.That(this.Player.GensMember!.Contribution, Is.EqualTo(contribution));
        return Task.CompletedTask;
    }

    private void ExpectRefusal(CancelEventArgs args, string? result)
    {
        var log = this.Views.TakeLog();
        Assert.That((args.Cancel, log.Length), Is.EqualTo((result is not null, result is null ? 0 : 1)));
        Assert.That(result is null || log[0].Contains(result), Is.True);
    }

    /// <summary>Starts a duel on the map where everybody is.</summary>
    private async Task StartDuelAsync(Player other)
    {
        var gate = PlayerWorld.Gate(this.World.FirstMap, 100, 100, 100, 100);
        this.World.Configuration.DuelConfiguration = new Model.DuelConfiguration { Id = Guid.NewGuid(), MaximumScore = 3, MinimumCharacterLevel = 1, Exit = gate };
        this.World.Configuration.DuelConfiguration.DuelAreas.Add(new Model.DuelArea { Id = Guid.NewGuid(), FirstPlayerGate = gate, SecondPlayerGate = gate, SpectatorsGate = gate });
        SetLevel(other, 50);
        var actions = new DuelActions();
        await actions.HandleDuelRequestAsync(this.Player, other).ConfigureAwait(false);
        await actions.HandleDuelResponseAsync(other, this.Player, true).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this.Player.DuelRoom?.State, this.Player.CurrentMap), Is.EqualTo((DuelState.DuelAccepted, this.World.FirstMap)));
    }

    private async Task MakeRankingAsync()
    {
        var ranking = GensRanking.Get(this.World);
        ranking.MakeDue();
        await ranking.RunIfDueAsync(this.World, this.Settings).ConfigureAwait(false);
        await GensRegister.ApplyRankingAsync(this.World, this.Settings, ranking.Places!).ConfigureAwait(false);
    }
}
