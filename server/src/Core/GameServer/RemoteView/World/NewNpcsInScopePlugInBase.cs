// <copyright file="NewNpcsInScopePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;

/// <summary>Shows monsters and other characters of the game which come into sight. Summoned monsters come last.</summary>
/// <param name="player">The player who sees them.</param>
/// <remarks>
/// The number of objects in a packet is not limited. Missing: marks in the number of the kind which depend on the player;
/// the things of the castle siege which have them don't exist yet.
/// </remarks>
public abstract class NewNpcsInScopePlugInBase(RemotePlayer player) : INewNpcsInScopePlugIn
{
    /// <summary>Gets the player who sees them.</summary>
    protected RemotePlayer Player { get; } = player;

    /// <inheritdoc />
    public async ValueTask NewNpcsInScopeAsync(IEnumerable<NonPlayerCharacter> newObjects, bool isSpawned = true)
    {
        var shown = newObjects.Select(x => new ShownNpc(x, x.GetId(this.Player).WithSpawnMark(isSpawned))).ToLookup(x => x.IsSummoned);
        if (shown[false].ToArray() is { Length: > 0 } npcs)
        {
            await this.SendNpcsAsync(npcs).ConfigureAwait(false);
        }

        if (shown[true].ToArray() is { Length: > 0 } summoned)
        {
            await this.SendSummonedAsync(summoned).ConfigureAwait(false);
        }
    }

    /// <summary>Sends the packet with those which nobody summoned.</summary>
    /// <param name="npcs">What the packet shows.</param>
    /// <returns>The task.</returns>
    private protected abstract ValueTask SendNpcsAsync(ShownNpc[] npcs);

    /// <summary>Sends the packet with the summoned monsters.</summary>
    /// <param name="monsters">What the packet shows.</param>
    /// <returns>The task.</returns>
    private protected abstract ValueTask SendSummonedAsync(ShownNpc[] monsters);
}
