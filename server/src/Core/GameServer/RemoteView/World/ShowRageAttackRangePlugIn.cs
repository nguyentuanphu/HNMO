// <copyright file="ShowRageAttackRangePlugIn.cs" company="HNMO">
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
/// Tells a Rage Fighter which targets are in range.
/// </summary>
/// <remarks>Kept as it was: the packet has five places, and more targets make it fail. Unconfirmed: places without a target stay 0.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowRageAttackRangePlugIn_Name), Description = nameof(PlugInResources.ShowRageAttackRangePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C480C639-A3EA-4A5C-BB82-422FCD24C920")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class ShowRageAttackRangePlugIn(RemotePlayer player) : IShowRageAttackRangePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowRageAttackRangeAsync(ushort skillId, IEnumerable<IIdentifiable> targets)
    {
        var ids = targets.Select(x => x.GetId(player)).ToArray();
        return player.Connection.SendPacketAsync(RageAttackRangeResponseRef.Length, data =>
        {
            var packet = new RageAttackRangeResponseRef(data) { SkillId = skillId };
            for (var i = 0; i < ids.Length; i++)
            {
                var entry = packet[i];
                entry.TargetId = ids[i];
            }
        });
    }
}
