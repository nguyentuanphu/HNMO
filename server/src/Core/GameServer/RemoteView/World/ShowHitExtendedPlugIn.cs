// <copyright file="ShowHitExtendedPlugIn.cs" company="HNMO">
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
/// Shows the damage of a hit in one packet.
/// </summary>
/// <remarks>Kept as it was: only English clients get it.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowHitExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowHitExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E79C8065-21A8-4774-B84F-5B8658F6A820")]
[MinimumClient(106, 3, ClientLanguage.English)]
public class ShowHitExtendedPlugIn(RemotePlayer player) : IShowHitPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo)
    {
        var (attributes, values) = (hitInfo.Attributes, target.Attributes);
        return player.Connection.SendObjectHitExtendedAsync(
            attributes.GetKind(),
            attributes.HasFlag(DamageAttributes.StreakHit),
            attributes.HasFlag(DamageAttributes.StreakFinalHit),
            attributes.HasFlag(DamageAttributes.Double),
            attributes.IsShownAsTriple(),
            hitInfo.Mark(target.GetId(player)),
            HitDescription.GetStatus(values[CombatAttribute.CurrentHealth], values[CombatAttribute.MaximumHealth]),
            HitDescription.GetStatus(values[CombatAttribute.CurrentShield], values[CombatAttribute.MaximumShield]),
            hitInfo.HealthDamage,
            hitInfo.ShieldDamage);
    }
}
