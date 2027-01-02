// <copyright file="PartyManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>The usual implementation of <see cref="IPartyManager"/>.</summary>
/// <param name="configuration">The configuration, which limits the size of a party.</param>
public sealed class PartyManager(GameConfiguration configuration) : IPartyManager
{
    private readonly Lock _lock = new();
    private readonly List<Party> _parties = [];

    private IReadOnlyList<Party> Parties
    {
        get
        {
            lock (this._lock)
            {
                this._parties.RemoveAll(x => x.IsClosed);
                return [.. this._parties];
            }
        }
    }

    /// <inheritdoc />
    public Party? CreateParty(Player master, Player member)
    {
        var party = new Party(configuration);
        if (!party.Begin(master, member))
        {
            return null;
        }

        lock (this._lock)
        {
            this._parties.RemoveAll(x => x.IsClosed);
            this._parties.Add(party);
        }

        return party;
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: whoever goes back to the selection of the character leaves the party for good.</remarks>
    public void OnMemberLeft(Player player, Guid characterId, bool isDisconnected)
    {
        if (player.Party is not { } party)
        {
            return;
        }

        if (isDisconnected)
        {
            party.KeepPlace(player, characterId);
        }
        else
        {
            party.Remove(player);
            if (party.IsClosed)
            {
                lock (this._lock)
                {
                    this._parties.Remove(party);
                }
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask OnMemberReconnectedAsync(Player player)
    {
        if (player.SelectedCharacter is { } character && this.Parties.FirstOrDefault(x => x.TryReturn(player, character.Id)) is { } party)
        {
            await party.UpdateAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask UpdateAsync()
    {
        foreach (var party in this.Parties)
        {
            await party.UpdateAsync().ConfigureAwait(false);
        }
    }
}
