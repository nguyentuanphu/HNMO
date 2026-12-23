// <copyright file="ShowHitExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the damage of a hit in one packet.
/// </summary>
/// <remarks>Kept as it was: only English clients get it. Missing: how the health and the shield which are left are written, so both stay 0.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("E79C8065-21A8-4774-B84F-5B8658F6A820")]
[MinimumClient(106, 3, ClientLanguage.English)]
public class ShowHitExtendedPlugIn(RemotePlayer player) : IShowHitPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo)
        => player.Connection.SendObjectHitExtendedAsync(hitInfo.Attributes.GetKind(), false, false, hitInfo.Attributes.HasFlag(DamageAttributes.Double), false, target.GetId(player), 0, 0, hitInfo.HealthDamage, hitInfo.ShieldDamage);
}
