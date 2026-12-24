// <copyright file="ShieldRecoveryHiatusPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Counts how long the shield of each player was left alone. Without this plug-in it never recovers by itself outside of safe places.</summary>
[Guid("7B4A9E2D-C1F5-48E3-A6B2-1E7D4C8F3A5B")]
[PlugIn]
public class ShieldRecoveryHiatusPlugIn : IPeriodicTaskPlugIn
{
    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            await player.RunLoggedAsync(() =>
            {
                player.UpdateShieldRecovery();
                return default;
            }).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // There is nothing to start.
    }
}
