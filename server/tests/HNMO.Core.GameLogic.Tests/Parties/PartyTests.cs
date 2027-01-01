// <copyright file="PartyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Parties;

using System.Threading;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests for the members of a <see cref="Party"/>.</summary>
[TestFixture]
internal class PartyTests
{
    private readonly List<(Player Player, PlayerViews Views)> _all = [];
    private PlayerWorld _world = null!;

    [SetUp]
    public void SetUp()
    {
        this._world = new();
        this._all.Clear();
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

    /// <summary>The first one leads the party. Everybody sees the list.</summary>
    [Test]
    public async Task CreateAsync()
    {
        var party = await this.CreateAsync(2).ConfigureAwait(false);
        Assert.That(party.PartyList, Is.EqualTo(this._all.Select(x => x.Player)));
        Assert.That((party.PartyMaster, this._all[0].Player.Party, this._all[1].Player.Party), Is.EqualTo((this._all[0].Player, party, party)));
        this.AssertViews(["party A B"], ["party A B"]);
    }

    /// <summary>Nobody is in two parties, or in one with itself.</summary>
    [Test]
    public async Task OnlyOnePartyAsync()
    {
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        var alone = await this.EnterAsync("Z").ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(alone, this._all[1].Player), Is.Null);
        Assert.That(this._world.PartyManager.CreateParty(this._all[1].Player, alone), Is.Null);
        Assert.That(this._world.PartyManager.CreateParty(alone, alone), Is.Null);
        Assert.That(party.Add(this._all[2].Player), Is.False);
        Assert.That((alone.Party, party.PartyList.Count), Is.EqualTo(((Party?)null, 3)));
        Assert.That(party.Add(alone), Is.True);
    }

    /// <summary>The configuration limits the size.</summary>
    [Test]
    public async Task MaximumSizeAsync()
    {
        this._world.Configuration.MaximumPartySize = 3;
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        var fourth = await this.EnterAsync("D").ConfigureAwait(false);
        Assert.That((party.Add(fourth), fourth.Party, party.PartyList.Count), Is.EqualTo((false, (Party?)null, 3)));
    }

    /// <summary>Many who come at once don't make it too big, and everybody is a member of the own party.</summary>
    [Test]
    public async Task ManyAtOnceAsync()
    {
        var first = await this.CreateAsync(2).ConfigureAwait(false);
        var second = this._world.PartyManager.CreateParty(await this.EnterAsync("X").ConfigureAwait(false), await this.EnterAsync("Y").ConfigureAwait(false))!;
        for (var i = 0; i < 6; i++)
        {
            await this.EnterAsync($"P{i}").ConfigureAwait(false);
        }

        Parallel.ForEach(this._all.Skip(4).SelectMany(x => new[] { (first, x.Player), (second, x.Player) }), x => x.Item1.Add(x.Player));
        Assert.That(first.PartyList.Count + second.PartyList.Count, Is.EqualTo(10));
        Assert.That(this._all.Select(x => x.Player).All(x => x.Party!.PartyList.Contains(x)), Is.True);
    }

    /// <summary>When the first one leaves, the next one leads. The one who leaves is told its place.</summary>
    [Test]
    public async Task MasterLeavesAsync()
    {
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        this.TakeViews();
        var left = this._all[0].Player;
        Assert.That((party.Remove(left), party.Remove(left)), Is.EqualTo((true, false)));
        Assert.That((left.Party, party.PartyMaster), Is.EqualTo(((Party?)null, this._all[1].Player)));
        this.AssertViews(["party without 0"], ["party B C"], ["party B C"]);
    }

    /// <summary>Nobody stays alone in a party.</summary>
    [Test]
    public async Task ClosesAsync()
    {
        var party = await this.CreateAsync(2).ConfigureAwait(false);
        this.TakeViews();
        party.Remove(this._all[1].Player);
        Assert.That((party.PartyList.Count, this._all[0].Player.Party, party.PartyMaster), Is.EqualTo((0, (Party?)null, (IPartyMember?)null)));
        this.AssertViews(["party without 0"], ["party without 1"]);
        Assert.That(party.Add(this._all[0].Player), Is.False);
        Assert.That(this._world.PartyManager.CreateParty(this._all[0].Player, this._all[1].Player), Is.Not.Null);
    }

    /// <summary>Whoever disconnects keeps the place, also the first one, and gets it back.</summary>
    [Test]
    public async Task ReconnectAsync()
    {
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        this.TakeViews();
        var gone = this._all[0].Player;
        var character = gone.SelectedCharacter!;
        await gone.DisposeAsync().ConfigureAwait(false);
        Assert.That(party.PartyMaster, Is.InstanceOf<OfflinePartyMember>());
        var place = party.PartyMaster!;
        Assert.That((place.Name, place.Id, place.CurrentMap, place.CurrentHealth, place.IsConnected), Is.EqualTo(("A", gone.Id, (GameMap?)null, 0u, false)));
        Assert.That((gone.Party, party.PartyList.Count), Is.EqualTo(((Party?)null, 3)));
        this.AssertViews([], ["party (A) B C"], ["party (A) B C"]);

        this._all[0] = await this._world.LogInAsync().ConfigureAwait(false);
        Assert.That(await this._all[0].Player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        Assert.That(this._all[0].Player.Party, Is.Null, "Only the plug-in brings it back.");
        this.TakeViews();
        await RejoinAsync(this._all[0].Player).ConfigureAwait(false);
        Assert.That((party.PartyMaster, this._all[0].Player.Party), Is.EqualTo((this._all[0].Player, party)));
        this.AssertViews(["party A B C"], ["party A B C"], ["party A B C"]);
        await RejoinAsync(this._all[0].Player).ConfigureAwait(false);
        await RejoinAsync(new TestTarget(100, 100)).ConfigureAwait(false);
        this.AssertViews([], [], []);
    }

    /// <summary>A place which waits counts for the size, and it can be taken away.</summary>
    [Test]
    public async Task RemoveOfflineAsync()
    {
        this._world.Configuration.MaximumPartySize = 3;
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        var character = this._all[2].Player.SelectedCharacter!;
        await this._all[2].Player.DisposeAsync().ConfigureAwait(false);
        var other = await this.EnterAsync("D").ConfigureAwait(false);
        Assert.That(party.Add(other), Is.False);
        Assert.That(party.Remove(party.PartyList[2]), Is.True);
        Assert.That(party.Add(other), Is.True);
        this._all[2] = await this._world.EnterAsync(character).ConfigureAwait(false);
        Assert.That(this._all[2].Player.Party, Is.Null);
    }

    /// <summary>When all are gone, or only places are left, the party ends.</summary>
    /// <param name="lastIsRemoved">Whether the last one leaves instead of disconnecting.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlyOfflineAsync(bool lastIsRemoved)
    {
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        var character = this._all[0].Player.SelectedCharacter!;
        await this._all[0].Player.DisposeAsync().ConfigureAwait(false);
        await this._all[1].Player.DisposeAsync().ConfigureAwait(false);
        Assert.That(party.PartyList, Has.Count.EqualTo(3));
        if (lastIsRemoved)
        {
            party.Remove(this._all[2].Player);
        }
        else
        {
            await this._all[2].Player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(party.PartyList, Is.Empty);
        this._all[0] = await this._world.EnterAsync(character).ConfigureAwait(false);
        Assert.That(this._all[0].Player.Party, Is.Null);
    }

    /// <summary>Whoever only goes back to the selection of the character leaves.</summary>
    [Test]
    public async Task CharacterSelectionAsync()
    {
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        await this._all[1].Player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(party.PartyList, Is.EqualTo(new[] { this._all[0].Player, this._all[2].Player }));
        Assert.That(party.Add(this._all[1].Player), Is.False, "Without a character nobody can join.");
    }

    /// <summary>The number of members nearby follows the party and the map. The own one doesn't count.</summary>
    [Test]
    public async Task NearbyMembersAsync()
    {
        await this.CreateAsync(3).ConfigureAwait(false);
        await this._world.PartyManager.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.GetNearby(), Is.EqualTo(new[] { 2f, 2f, 2f }));
        await this._all[2].Player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 5, 5, 5, 5)).ConfigureAwait(false);
        await this._world.PartyManager.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.GetNearby(), Is.EqualTo(new[] { 1f, 1f, 0f }));
        this._all[0].Player.Party!.Remove(this._all[2].Player);
        this._all[0].Player.Party!.Remove(this._all[1].Player);
        Assert.That(this.GetNearby(), Is.EqualTo(new[] { 0f, 0f, 0f }));
    }

    /// <summary>The health is only shown when it's needed.</summary>
    [Test]
    public async Task HealthAsync()
    {
        await this.CreateAsync(2).ConfigureAwait(false);
        this.TakeViews();
        this._all[1].Views.IsPartyHealthOutdated = true;
        await this._world.PartyManager.UpdateAsync().ConfigureAwait(false);
        await this._world.PartyManager.UpdateAsync().ConfigureAwait(false);
        this.AssertViews([], ["party health 50 50"]);
    }

    /// <summary>A client which doesn't answer gets no further health until it does, so that nothing piles up.</summary>
    [Test]
    public async Task SlowClientAsync()
    {
        await this.CreateAsync(2).ConfigureAwait(false);
        this.TakeViews();
        var answer = new TaskCompletionSource();
        var (player, views) = this._all[1];
        views.PartyHealthAnswer = answer.Task;
        for (var i = 0; i < 5; i++)
        {
            views.IsPartyHealthOutdated = true;
            await this._world.PartyManager.UpdateAsync().ConfigureAwait(false);
            Assert.That(() => views.IsPartyHealthOutdated, Is.EqualTo(i > 0).After(50, 5));
        }

        views.PartyHealthAnswer = Task.CompletedTask;
        answer.SetResult();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(views.IsPartyHealthOutdated, Is.True, "Nothing has waited.");
        await this._world.PartyManager.UpdateAsync().ConfigureAwait(false);
        this.AssertViews([], ["party health 50 50", "party health 50 50"]);
        Assert.That(player.Party, Is.Not.Null);
    }

    /// <summary>Of several places which wait, everybody gets the own one.</summary>
    [Test]
    public async Task OwnPlaceAsync()
    {
        var party = await this.CreateAsync(3).ConfigureAwait(false);
        var character = this._all[2].Player.SelectedCharacter!;
        await this._all[1].Player.DisposeAsync().ConfigureAwait(false);
        await this._all[2].Player.DisposeAsync().ConfigureAwait(false);
        this._all[2] = await this._world.EnterAsync(character).ConfigureAwait(false);
        await RejoinAsync(this._all[2].Player).ConfigureAwait(false);
        Assert.That(party.PartyList.Select(x => x.IsConnected), Is.EqualTo(new[] { true, false, true }));
        Assert.That(party.PartyList[2], Is.EqualTo(this._all[2].Player));
    }

    private static ValueTask RejoinAsync(ILocateable added) => new PartyAutoRejoinPlugIn().ObjectAddedToMapAsync(added.CurrentMap!, added);

    private float[] GetNearby() => [.. this._all.Select(x => x.Player.Attributes![Stats.NearbyPartyMemberCount])];

    private async Task<Player> EnterAsync(string name)
    {
        var character = this._world.Character();
        character.Name = name;
        var result = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._all.Add(result);
        return result.Player;
    }

    private async Task<Party> CreateAsync(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await this.EnterAsync(((char)('A' + i)).ToString()).ConfigureAwait(false);
        }

        this.TakeViews();
        var party = this._world.PartyManager.CreateParty(this._all[0].Player, this._all[1].Player)!;
        foreach (var (player, _) in this._all.Skip(2))
        {
            Assert.That(party.Add(player), Is.True);
        }

        return party;
    }

    private void TakeViews()
    {
        Thread.Sleep(30);
        this._all.ForEach(x => x.Views.TakeLog());
    }

    private void AssertViews(params string[][] expected)
    {
        Assert.That(() => this._all.Select(x => x.Views.Lines.Where(entry => entry.StartsWith("party", StringComparison.Ordinal)).ToArray()).ToArray(), Is.EqualTo(expected).After(2000, 5));
        this._all.ForEach(x => x.Views.TakeLog());
    }
}
