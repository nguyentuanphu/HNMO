// <copyright file="ShowRageAttackPlugIn.cs" company="HNMO">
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
/// Shows an attack of a Rage Fighter.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowRageAttackPlugIn_Name), Description = nameof(PlugInResources.ShowRageAttackPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F3E2FA03-AA87-4D61-855C-8ECAF990E108")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class ShowRageAttackPlugIn(RemotePlayer player) : IShowRageAttackPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowAttackAsync(IIdentifiable attacker, IIdentifiable? target, ushort skillId)
        => player.Connection.SendRageAttackAsync(skillId, attacker.GetId(player), target.GetId(player));
}
