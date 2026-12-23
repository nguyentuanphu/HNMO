// <copyright file="ShowSkillAnimationPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows old clients skills which are used on somebody.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("8DED7CDF-AB3E-4CCB-A817-604560120320")]
public class ShowSkillAnimationPlugIn075(RemotePlayer player) : ShowSkillAnimationPlugInBase(player)
{
    /// <inheritdoc />
    /// <remarks>These clients don't know it.</remarks>
    public override ValueTask ShowComboAnimationAsync(IAttacker attacker, IAttackable? target) => default;

    /// <inheritdoc />
    /// <remarks>These clients don't know it.</remarks>
    public override ValueTask ShowNovaStartAsync(IAttacker attacker) => default;

    /// <inheritdoc />
    protected override ValueTask SendAsync(ushort skill, ushort attacker, ushort target, bool effectApplied)
        => this.Player.Connection.SendSkillAnimation075Async((byte)skill, attacker, target, effectApplied);
}
