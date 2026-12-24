// <copyright file="PartyAutoRejoinPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Gives players who have lost their connection their place in the party back.</summary>
/// <remarks>It waits until the player is on its map, because the client has everything else then. Later maps change nothing.</remarks>
[Guid("013406B3-02AD-45EF-906B-177CBEC9B2D4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyAutoRejoinPlugIn_Name), Description = nameof(PlugInResources.PartyAutoRejoinPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class PartyAutoRejoinPlugIn : IObjectAddedToMapPlugIn
{
    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
        => addedObject is Player { Party: null } player ? player.GameContext.PartyManager.OnMemberReconnectedAsync(player) : default;
}
