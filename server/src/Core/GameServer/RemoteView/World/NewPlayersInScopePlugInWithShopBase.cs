// <copyright file="NewPlayersInScopePlugInWithShopBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.GameLogic.Views.Gens;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Shows players who come into sight, and their shops.</summary>
/// <param name="player">The player who sees them.</param>
public abstract class NewPlayersInScopePlugInWithShopBase(RemotePlayer player) : NewPlayersInScopePlugInBase(player)
{
    /// <inheritdoc />
    protected override async ValueTask ShowDetailsAsync(IReadOnlyCollection<Player> players)
    {
        if (players.Where(x => x.ShopStorage is { StoreOpen: true }).ToList() is { Count: > 0 } sellers)
        {
            await this.Player.InvokeViewPlugInAsync<IShowShopsOfPlayersPlugIn>(x => x.ShowShopsOfPlayersAsync(sellers)).ConfigureAwait(false);
        }

        await base.ShowDetailsAsync(players).ConfigureAwait(false);
        if (players.Where(x => x.GensMember is not null).ToList() is { Count: > 0 } members)
        {
            await this.Player.InvokeViewPlugInAsync<IAssignPlayersToGensPlugIn>(x => x.AssignPlayersToGensAsync(members)).ConfigureAwait(false);
        }
    }
}
