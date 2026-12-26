// <copyright file="ShowChainLightningPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows a lightning which jumps from one target to the next.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowChainLightningPlugIn_Name), Description = nameof(PlugInResources.ShowChainLightningPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8A78EE23-7AD5-4D08-BE17-B0F6B0CB7309")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class ShowChainLightningPlugIn(RemotePlayer player) : IShowChainLightningPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLightningChainAnimationAsync(IAttacker attacker, Skill skill, IReadOnlyCollection<IAttackable> targets)
    {
        var ids = targets.Select(x => x.GetId(player)).ToArray();
        return player.Connection.SendPacketAsync(ChainLightningHitInfoRef.GetRequiredSize(ids.Length), data =>
        {
            var packet = new ChainLightningHitInfoRef(data)
            {
                SkillNumber = (ushort)skill.Number,
                PlayerId = attacker.GetId(player),
                TargetCount = (byte)ids.Length,
            };
            for (var i = 0; i < ids.Length; i++)
            {
                var entry = packet[i];
                entry.TargetId = ids[i];
            }
        });
    }
}
