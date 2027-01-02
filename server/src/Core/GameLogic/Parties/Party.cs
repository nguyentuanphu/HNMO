// <copyright file="Party.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics.Metrics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Parties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Party;

/// <summary>Players who fight together. It ends when less than two members or no connected ones are left.</summary>
/// <remarks>
/// The own lock is taken before the ones of the players, never the other way. Unconfirmed: whoever leaves is told its own former
/// place, and so is everybody when the party ends; the others get the new list. The next one leads when the first one leaves, even
/// if it isn't connected.
/// </remarks>
public sealed class Party
{
    private static readonly Meter Meter = new("HNMO.GameLogic.Party");
    private static readonly UpDownCounter<int> Count = Meter.CreateUpDownCounter<int>("PartyCount");

    private readonly Lock _lock = new();
    private readonly GameConfiguration _configuration;
    private readonly Action<Party>? _onClosed;
    private readonly LatestViews _healthViews = new();
    private volatile IReadOnlyList<IPartyMember> _members = [];
    private volatile bool _isClosed;

    /// <summary>Initializes a new instance of the <see cref="Party"/> class.</summary>
    /// <param name="configuration">The configuration, which limits the size.</param>
    /// <param name="onClosed">Optional callback invoked immediately when the party closes.</param>
    internal Party(GameConfiguration configuration, Action<Party>? onClosed = null)
    {
        this._configuration = configuration;
        this._onClosed = onClosed;
    }

    /// <summary>Gets the stable identifier of this party instance.</summary>
    public Guid PartyId { get; } = Guid.NewGuid();

    /// <summary>Gets the members of this moment. The list never changes, there is a new one instead.</summary>
    public IReadOnlyList<IPartyMember> PartyList => this._members;

    /// <summary>Gets the one who leads; <c>null</c> when the party has ended.</summary>
    public IPartyMember? PartyMaster => this._members is [var first, ..] ? first : null;

    /// <summary>Gets a value indicating whether the party has ended.</summary>
    public bool IsClosed => this._isClosed;

    /// <summary>Lets a player join.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if the party is full or has ended, or if the player has no character in the world or a party already.</returns>
    public bool Add(Player player)
    {
        lock (this._lock)
        {
            if (this._isClosed || this._members.Count >= this._configuration.MaximumPartySize || !player.TryJoin(this))
            {
                return false;
            }

            this.Change([.. this._members, player]);
        }

        this.StartViews(this._members);
        return true;
    }

    /// <summary>Takes a member out, also one who isn't connected.</summary>
    /// <param name="member">The member.</param>
    /// <returns><c>false</c> if it's not in this party.</returns>
    public bool Remove(IPartyMember member)
    {
        IReadOnlyList<IPartyMember> before;
        lock (this._lock)
        {
            before = this._members;
            if (!before.Contains(member))
            {
                return false;
            }

            Leave(member, before);
            this.Change([.. before.Where(x => x != member)]);
        }

        this.StartViews(before);
        PartyVoiceRelayService.ClearMemberForContext(member);
        return true;
    }

    /// <summary>Counts for each member who is nearby, and shows the health where it has changed.</summary>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync()
    {
        var members = this._members;
        foreach (var player in members.OfType<Player>())
        {
            var observers = await player.GetObserversAsync().ConfigureAwait(false);
            player.SetNearbyMembers(this, members.Count(x => x is Player other && observers.Contains(other)));
            this._healthViews.Show<IPartyHealthViewPlugIn>(player, x => player.Party == this && x.IsHealthUpdateNeeded() ? x.UpdatePartyHealthAsync() : default);
        }
    }

    /// <summary>Begins with two players.</summary>
    /// <param name="master">The one who leads.</param>
    /// <param name="member">The other one.</param>
    /// <returns><c>false</c> if it's not possible. Then nobody is in this party.</returns>
    internal bool Begin(Player master, Player member)
    {
        lock (this._lock)
        {
            if (!master.TryJoin(this))
            {
                this._isClosed = true;
                return false;
            }

            if (!member.TryJoin(this))
            {
                master.LeaveParty();
                this._isClosed = true;
                return false;
            }

            Count.Add(1);
            this.Change([master, member]);
        }

        this.StartViews(this._members);
        return true;
    }

    /// <summary>Keeps the place of a player who has disconnected.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterId">The stored id of the character.</param>
    internal void KeepPlace(Player player, Guid characterId)
    {
        IReadOnlyList<IPartyMember> before;
        lock (this._lock)
        {
            before = this._members;
            if (!before.Contains(player))
            {
                return;
            }

            player.LeaveParty();
            this.Change([.. before.Select(x => x == player ? new OfflinePartyMember(player, characterId) : x)]);
        }

        this.StartViews(before);
    }

    /// <summary>Gives a player the place back which was kept for the character.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterId">The stored id of the character.</param>
    /// <returns><c>false</c> if there is none.</returns>
    internal bool TryReturn(Player player, Guid characterId)
    {
        lock (this._lock)
        {
            if (this._members.FirstOrDefault(x => x is OfflinePartyMember place && place.CharacterId == characterId) is not { } place || !player.TryJoin(this))
            {
                return false;
            }

            this.Change([.. this._members.Select(x => x == place ? player : x)]);
        }

        this.StartViews(this._members);
        return true;
    }

    private static void Leave(IPartyMember member, IReadOnlyList<IPartyMember> before)
    {
        if (member is not Player player)
        {
            return;
        }

        player.LeaveParty();
        var index = (byte)before.TakeWhile(x => x != member).Count();
        MapPresence.Of(player).Views.Add(() => player.ShowAsync<IPartyMemberRemovedPlugIn>(x => x.PartyMemberRemovedAsync(index)));
    }

    /// <summary>Sets the new members, or ends the party. The order of what is shown is the order of the changes, because it's called under the lock.</summary>
    private void Change(IReadOnlyList<IPartyMember> members)
    {
        if (members.Count < 2 || !members.Any(x => x.IsConnected))
        {
            foreach (var member in members)
            {
                Leave(member, members);
            }

            this._isClosed = true;
            this._members = [];
            Count.Add(-1);
            this._onClosed?.Invoke(this);
            return;
        }

        this._members = members;
        foreach (var player in members.OfType<Player>())
        {
            MapPresence.Of(player).Views.Add(() => player.ShowAsync<IUpdatePartyListPlugIn>(x => player.Party == this ? x.UpdatePartyListAsync() : default));
        }
    }

    private void StartViews(IReadOnlyList<IPartyMember> members)
    {
        foreach (var player in members.OfType<Player>())
        {
            MapPresence.Of(player).Views.Start();
        }
    }
}
