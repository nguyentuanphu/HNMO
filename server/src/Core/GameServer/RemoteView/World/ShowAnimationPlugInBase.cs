// <copyright file="ShowAnimationPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows how somebody moves without walking.
/// </summary>
/// <remarks>Missing: the number of the attack of a monster, and what differs between the versions.</remarks>
/// <param name="player">The player who sees it.</param>
public abstract class ShowAnimationPlugInBase(RemotePlayer player) : IShowAnimationPlugIn
{
    private const byte MonsterAttack = 0;

    /// <inheritdoc />
    public ValueTask ShowAnimationAsync(IIdentifiable animatingObj, byte animation, IIdentifiable? targetObj, Direction direction)
        => player.Connection.SendObjectAnimationAsync(animatingObj.GetId(player), direction.ToPacketByte(), animation, targetObj.GetId(player));

    /// <inheritdoc />
    public ValueTask ShowMonsterAttackAnimationAsync(IIdentifiable animatingObj, IIdentifiable? targetObj, Direction direction)
        => this.ShowAnimationAsync(animatingObj, MonsterAttack, targetObj, direction);
}
