// <copyright file="ShowHitPlugIn.cs" company="HNMO">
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
/// Shows the damage of a hit. A packet can hold up to 65535 points, so more of them come in several packets.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("BB59DE05-D3A1-4B52-A1C6-975DECF0F1A3")]
public class ShowHitPlugIn(RemotePlayer player) : IShowHitPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo)
    {
        var id = target.GetId(player);
        var code = player.ClientVersion.GetHitCode();
        var (health, shield) = (hitInfo.HealthDamage, hitInfo.ShieldDamage);
        do
        {
            var (healthPart, shieldPart) = ((ushort)Math.Min(health, ushort.MaxValue), (ushort)Math.Min(shield, ushort.MaxValue));
            await player.Connection.SendObjectHitAsync(code, id, healthPart, hitInfo.Attributes.GetKind(), false, false, hitInfo.Attributes.HasFlag(DamageAttributes.Double), false, shieldPart).ConfigureAwait(false);
            health -= healthPart;
            shield -= shieldPart;
        }
        while (health > 0 || shield > 0);
    }
}
