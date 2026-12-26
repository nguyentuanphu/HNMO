// <copyright file="ObjectGotKilledPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that somebody died.
/// </summary>
/// <remarks>Missing: the skill, which a death doesn't know.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ObjectGotKilledPlugIn_Name), Description = nameof(PlugInResources.ObjectGotKilledPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("FBE6666E-4425-4F33-B7C7-FC9B5FA36430")]
public class ObjectGotKilledPlugIn(RemotePlayer player) : IObjectGotKilledPlugIn
{
    /// <inheritdoc />
    public ValueTask ObjectGotKilledAsync(IAttackable killedObject, IAttacker? killerObject)
        => player.Connection.SendObjectGotKilledAsync(killedObject.GetId(player), 0, killerObject.GetId(player));
}
