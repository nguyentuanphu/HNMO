// <copyright file="PartyActionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Parties;

using System.Threading;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using Party = HNMO.GameLogic.Party;

/// <summary>Tests for what players can do with a <see cref="Party"/>.</summary>
[TestFixture]
internal class PartyActionTests
{
    private readonly List<(Player Player, PlayerViews Views)> _all = [];
    private PlayerWorld _world = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new();
        this._all.Clear();
        foreach (var name in new[] { "A", "B", "C", "D" })
        {
            var character = this._world.Character();
            character.Name = name;
            this._all.Add(await this._world.EnterAsync(character).ConfigureAwait(false));
        }

        this.TakeViews();
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>The asked player answers with yes, and the one who asked leads the new party.</summary>
    [Test]
    public async Task AcceptAsync()
    {
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        Assert.That((this[1].PlayerState.CurrentState, this[1].LastPartyRequester, this[0].PlayerState.CurrentState), Is.EqualTo((PlayerState.PartyRequest, this[0], PlayerState.EnteredWorld)));
        this.AssertViews(["BlueNormal: You have asked B to join your party."], ["party with A?"], [], []);
        await PartyResponseAsync(this[1], true).ConfigureAwait(false);
        Assert.That(this[0].Party?.PartyList, Is.EqualTo(new[] { this[0], this[1] }));
        Assert.That((this[1].PlayerState.CurrentState, this[1].LastPartyRequester), Is.EqualTo((PlayerState.EnteredWorld, (Player?)null)));
        this.AssertViews(["party A B"], ["party A B"], [], []);
        await this.RequestAsync(0, 2).ConfigureAwait(false);
        await PartyResponseAsync(this[2], true).ConfigureAwait(false);
        Assert.That(this[0].Party!.PartyList, Is.EqualTo(new[] { this[0], this[1], this[2] }));
    }

    /// <summary>After a no, the player can be asked again.</summary>
    [Test]
    public async Task RefuseAsync()
    {
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        await PartyResponseAsync(this[1], false).ConfigureAwait(false);
        Assert.That((this[0].Party, this[1].Party, this[1].PlayerState.CurrentState), Is.EqualTo(((Party?)null, (Party?)null, PlayerState.EnteredWorld)));
        await this.RequestAsync(2, 1).ConfigureAwait(false);
        Assert.That(this[1].LastPartyRequester, Is.EqualTo(this[2]));
    }

    /// <summary>Whoever is in a party, or was just asked, can't be asked. Only the leader asks others.</summary>
    [Test]
    public async Task NotPossibleAsync()
    {
        this._world.PartyManager.CreateParty(this[0], this[1]);
        await this.RequestAsync(2, 3).ConfigureAwait(false);
        this.TakeViews();
        await this.RequestAsync(0, 3).ConfigureAwait(false);
        await this.RequestAsync(2, 1).ConfigureAwait(false);
        await this.RequestAsync(1, 2).ConfigureAwait(false);
        await this.RequestAsync(1, 0).ConfigureAwait(false);
        this.AssertViews(
            ["BlueNormal: D is already in a party."],
            ["BlueNormal: Only the leader of the party can do this.", "BlueNormal: A is already in a party."],
            ["BlueNormal: B is already in a party."],
            []);
        Assert.That(this[2].LastPartyRequester, Is.Null);
    }

    /// <summary>Whoever talks to a merchant isn't asked, and neither is the own player.</summary>
    [Test]
    public async Task BusyAsync()
    {
        await this[1].PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        await this.RequestAsync(0, 0).ConfigureAwait(false);
        Assert.That((this[1].LastPartyRequester, this[0].LastPartyRequester), Is.EqualTo(((Player?)null, (Player?)null)));
        this.AssertViews([], [], [], []);
        await PartyResponseAsync(this[1], true).ConfigureAwait(false);
        Assert.That((this[1].Party, this[1].PlayerState.CurrentState), Is.EqualTo(((Party?)null, PlayerState.NpcDialogOpened)));
    }

    /// <summary>If the answer is faster than the note of who has asked, the player can still be asked again.</summary>
    [Test]
    public async Task FastAnswerAsync()
    {
        var answering = Task.CompletedTask;
        this[1].PlayerState.StateChanged += (_, e) =>
        {
            if (e.Current == PlayerState.PartyRequest && answering.IsCompleted)
            {
                using (ExecutionContext.SuppressFlow())
                {
                    answering = Task.Run(() => PartyResponseAsync(this[1], false).AsTask());
                }

                Thread.Sleep(20);
            }
        };
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        await answering.ConfigureAwait(false);
        Assert.That((this[1].PlayerState.CurrentState, this[1].LastPartyRequester), Is.EqualTo((PlayerState.EnteredWorld, (Player?)null)));
    }

    /// <summary>What happened between the question and the answer counts.</summary>
    [Test]
    public async Task LateAnswerAsync()
    {
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        this._world.PartyManager.CreateParty(this[2], this[0]);
        await PartyResponseAsync(this[1], true).ConfigureAwait(false);
        Assert.That(this[1].Party, Is.Null, "The one who asked doesn't lead the party.");

        await this.RequestAsync(2, 1).ConfigureAwait(false);
        await this[2].DisconnectAsync().ConfigureAwait(false);
        await PartyResponseAsync(this[1], true).ConfigureAwait(false);
        Assert.That((this[1].Party, this[1].PlayerState.CurrentState), Is.EqualTo(((Party?)null, PlayerState.EnteredWorld)));
    }

    /// <summary>A question ends without an answer when the asked player dies or leaves the world. It can be asked again then.</summary>
    /// <param name="dies">Whether it dies.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NoAnswerAsync(bool dies)
    {
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        if (dies)
        {
            await this[1].TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        }
        else
        {
            await this[1].RemoveFromGameAsync().ConfigureAwait(false);
        }

        Assert.That(() => this[1].LastPartyRequester, Is.Null.After(2000, 5));
        await PartyResponseAsync(this[1], true).ConfigureAwait(false);
        Assert.That(this[1].Party, Is.Null);
    }

    /// <summary>If the question ends just when it comes, for example because the player dies, nothing of it is left.</summary>
    [Test]
    public async Task EndsAtTheQuestionAsync()
    {
        var ending = ValueTask.FromResult(false);
        this[1].PlayerState.StateChanged += (_, e) =>
        {
            if (e.Current == PlayerState.PartyRequest)
            {
                ending = this[1].PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld);
            }
        };
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        Assert.That(await ending.ConfigureAwait(false), Is.True);
        Assert.That(this[1].LastPartyRequester, Is.Null);
        this.AssertViews([], [], [], []);
    }

    /// <summary>A plug-in can prevent the question.</summary>
    [Test]
    public async Task PlugInAsync()
    {
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPartyRequestingPlugIn>(new NoParties());
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        Assert.That(this[1].LastPartyRequester, Is.Null);
        this.AssertViews([], [], [], []);
    }

    /// <summary>Whoever has come into a party since the question can't join another one, and no plug-in is asked for that.</summary>
    /// <param name="isInParty">Whether the asked player is in a party when it answers.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AnswerInPartyAsync(bool isInParty)
    {
        await this.RequestAsync(0, 1).ConfigureAwait(false);
        var party = isInParty ? this._world.PartyManager.CreateParty(this[2], this[1]) : null;
        var plugIn = new NoParties();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPartyRequestingPlugIn>(plugIn);
        await PartyResponseAsync(this[1], true).ConfigureAwait(false);
        Assert.That((this[1].Party, this[0].Party, this[1].LastPartyRequester, plugIn.Count), Is.EqualTo((party, (Party?)null, (Player?)null, isInParty ? 0 : 1)));
    }

    /// <summary>The leader sends anybody away, the others only themselves.</summary>
    [Test]
    public async Task KickAsync()
    {
        var party = this._world.PartyManager.CreateParty(this[0], this[1])!;
        party.Add(this[2]);
        party.Add(this[3]);
        var action = new PartyKickAction();
        await action.KickPlayerAsync(this[1], 2).ConfigureAwait(false);
        await action.KickPlayerAsync(this[1], 0).ConfigureAwait(false);
        await action.KickPlayerAsync(this[0], 4).ConfigureAwait(false);
        Assert.That(party.PartyList, Has.Count.EqualTo(4));
        await action.KickPlayerAsync(this[0], 2).ConfigureAwait(false);
        Assert.That(party.PartyList, Is.EqualTo(new[] { this[0], this[1], this[3] }));
        await action.KickPlayerAsync(this[3], 2).ConfigureAwait(false);
        Assert.That(party.PartyList, Is.EqualTo(new[] { this[0], this[1] }));
        await action.KickPlayerAsync(this[3], 0).ConfigureAwait(false);
        await action.KickPlayerAsync(this[0], 0).ConfigureAwait(false);
        Assert.That(party.PartyList, Is.Empty);
    }

    /// <summary>The list is shown to a member who asks for it.</summary>
    [Test]
    public async Task ListAsync()
    {
        this._world.PartyManager.CreateParty(this[0], this[1]);
        this.TakeViews();
        var action = new PartyListRequestAction();
        await action.RequestPartyListAsync(this[1]).ConfigureAwait(false);
        await action.RequestPartyListAsync(this[2]).ConfigureAwait(false);
        this.AssertViews([], ["party A B"], [], []);
    }

    private Player this[int index] => this._all[index].Player;

    private static ValueTask PartyResponseAsync(Player player, bool accepted) => new PartyResponseAction().HandleResponseAsync(player, accepted);

    private ValueTask RequestAsync(int from, int to) => new PartyRequestAction().HandlePartyRequestAsync(this[from], this[to]);

    private void TakeViews()
    {
        Thread.Sleep(30);
        this._all.ForEach(x => x.Views.TakeLog());
    }

    private void AssertViews(params string[][] expected)
    {
        Assert.That(() => this._all.Select(x => x.Views.Lines.ToArray()).ToArray(), Is.EqualTo(expected).After(2000, 5));
        this._all.ForEach(x => x.Views.TakeLog());
    }

    [System.Runtime.InteropServices.Guid("4D0B7B0A-6F3C-4B8E-9C55-0D7A1F2E3B4C")]
    private sealed class NoParties : IPartyRequestingPlugIn
    {
        public int Count { get; private set; }

        public ValueTask PartyRequestingAsync(PartyRequestingArgs args)
        {
            this.Count++;
            args.Cancel = args.Requester.Name == "A" && args.Receiver.Name == "B";
            return default;
        }
    }
}
