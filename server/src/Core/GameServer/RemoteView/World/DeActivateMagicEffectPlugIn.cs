// <copyright file="DeActivateMagicEffectPlugIn.cs" company="HNMO">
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
/// Shows which effects begin and end.
/// </summary>
/// <remarks>Missing: when the effects of consumed items are also shown with their remaining time.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("67642604-8ABB-44B9-A668-989CB3B28E89")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class DeActivateMagicEffectPlugIn(RemotePlayer player) : IActivateMagicEffectPlugIn, IDeactivateMagicEffectPlugIn
{
    /// <inheritdoc />
    public ValueTask ActivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject) => this.SendAsync(effect, affectedObject, true);

    /// <inheritdoc />
    public ValueTask DeactivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject) => this.SendAsync(effect, affectedObject, false);

    private ValueTask SendAsync(MagicEffect effect, IAttackable affectedObject, bool isActive)
        => player.Connection.SendMagicEffectStatusAsync(isActive, affectedObject.GetId(player), (byte)effect.Id);
}
