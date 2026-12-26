// <copyright file="DeActivateMagicEffectPlugIn075.cs" company="HNMO">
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
/// Shows old clients which effects end.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DeActivateMagicEffectPlugIn075_Name), Description = nameof(PlugInResources.DeActivateMagicEffectPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("3CF8BFBA-FBDA-431D-9806-86B3DEC3AD54")]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class DeActivateMagicEffectPlugIn075(RemotePlayer player) : IDeactivateMagicEffectPlugIn
{
    /// <inheritdoc />
    public ValueTask DeactivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject)
        => effect.Id > 0 ? player.Connection.SendMagicEffectCancelled075Async((byte)effect.Id, affectedObject.GetId(player)) : default;
}
