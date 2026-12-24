// <copyright file="SoccerSpawnGatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Properties;

/// <summary>Whoever dies during a soccer match between guilds comes back to the ground.</summary>
[Guid("8C4E1F0B-7A93-4D65-B0C8-2E5F9A1D6B37")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SoccerSpawnGatePlugIn_Name), Description = nameof(PlugInResources.SoccerSpawnGatePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SoccerSpawnGatePlugIn : IPlayerSpawnGateSelectionPlugIn
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: that it doesn't matter where the player has died.</remarks>
    public ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args)
    {
        if (player.GuildWarContext is { State: GuildWarState.Started, Match.Battle: { } battle })
        {
            args.Gate = battle.GetReturnGate();
        }

        return default;
    }
}
