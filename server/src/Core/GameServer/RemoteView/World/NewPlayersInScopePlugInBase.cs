// <copyright file="NewPlayersInScopePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.World;

/// <summary>Shows players who come into sight, each one in its own packet.</summary>
/// <param name="player">The player who sees them.</param>
public abstract class NewPlayersInScopePlugInBase(RemotePlayer player) : INewPlayersInScopePlugIn
{
    /// <summary>Gets the player who sees them.</summary>
    protected RemotePlayer Player { get; } = player;

    /// <inheritdoc />
    public async ValueTask NewPlayersInScopeAsync(IEnumerable<Player> newObjects, bool isSpawned = true)
    {
        Player[] players = [.. newObjects];
        foreach (var other in players)
        {
            if (other.SelectedCharacter is not null && other.Attributes is not null)
            {
                var id = other.GetId(this.Player).WithSpawnMark(isSpawned || this.IsMarked(other));
                await this.SendAsync(new ShownPlayer(other, id, this.Player.AppearanceSerializer)).ConfigureAwait(false);
            }
        }

        await this.ShowDetailsAsync(players).ConfigureAwait(false);
    }

    /// <summary>Gets a value indicating whether a player always counts as one who has just come to the map.</summary>
    /// <param name="other">The player.</param>
    /// <returns><c>true</c> if so.</returns>
    protected virtual bool IsMarked(Player other) => false;

    /// <summary>Shows more about the players, after all of them were sent.</summary>
    /// <param name="players">The players.</param>
    /// <returns>The task.</returns>
    protected virtual async ValueTask ShowDetailsAsync(IReadOnlyCollection<Player> players)
    {
        if (players.Where(x => x.GuildStatus is not null).ToList() is { Count: > 0 } members)
        {
            await this.Player.InvokeViewPlugInAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayersToGuildAsync(members, true)).ConfigureAwait(false);
        }
    }

    /// <summary>Sends the packet of a player.</summary>
    /// <param name="shown">What the packet shows.</param>
    /// <returns>The task.</returns>
    private protected abstract ValueTask SendAsync(ShownPlayer shown);
}
