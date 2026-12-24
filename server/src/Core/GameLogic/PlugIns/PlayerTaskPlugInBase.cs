// <copyright file="PlayerTaskPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Does something for each player every second. What fails for one doesn't stop it for the others.</summary>
public abstract class PlayerTaskPlugInBase : IPeriodicTaskPlugIn
{
    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            await player.RunLoggedAsync(() => this.UpdateAsync(player)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public virtual void ForceStart()
    {
        // There is nothing to start.
    }

    /// <summary>Does it for one player. The others wait for it.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask UpdateAsync(Player player);
}
