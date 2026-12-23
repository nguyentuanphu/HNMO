// <copyright file="ObjectMovedPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;

/// <summary>Shows how objects move.</summary>
/// <param name="player">The player who sees it.</param>
/// <remarks>
/// Unconfirmed: the packet doesn't contain the directions of a walk by default; and after a teleport, the object itself is
/// the target of the shown skill, whose effect is applied.
/// </remarks>
public abstract class ObjectMovedPlugInBase(RemotePlayer player) : IObjectMovedPlugIn
{
    private const short TeleportTargetNumber = 0x0F;

    /// <summary>Gets or sets a value indicating whether the client gets the direction of each step.</summary>
    public bool SendWalkDirections { get; set; }

    /// <summary>Gets the player who sees it.</summary>
    protected RemotePlayer Player { get; } = player;

    /// <inheritdoc />
    public ValueTask ObjectMovedAsync(ILocateable movedObject, MoveType moveType) => moveType switch
    {
        MoveType.Walk => this.ShowWalkAsync(movedObject),
        MoveType.Teleport => this.ShowTeleportAsync(movedObject),
        _ => this.Player.Connection.SendObjectMovedAsync(this.Player.ClientVersion.GetInstantMoveCode(), movedObject.GetId(this.Player), movedObject.Position.X, movedObject.Position.Y),
    };

    /// <summary>Shows a walk.</summary>
    /// <param name="movedObject">The object.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="steps">The directions.</param>
    /// <returns>The task.</returns>
    private protected abstract ValueTask SendWalkAsync(ILocateable movedObject, Point target, WalkingSteps steps);

    private ValueTask ShowWalkAsync(ILocateable movedObject)
    {
        var steps = this.SendWalkDirections && movedObject is ISupportWalk walking ? walking.WalkingSteps : [];
        return this.SendWalkAsync(movedObject, movedObject.GetTarget(), WalkingSteps.Pack(steps, (movedObject as IRotatable)?.Rotation ?? Direction.Undefined));
    }

    private async ValueTask ShowTeleportAsync(ILocateable movedObject)
    {
        if (movedObject is Player other)
        {
            await this.Player.InvokeViewPlugInAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([other], false)).ConfigureAwait(false);
        }
        else if (movedObject is NonPlayerCharacter npc)
        {
            await this.Player.InvokeViewPlugInAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync([npc], false)).ConfigureAwait(false);
        }

        if (movedObject is IAttacker attacker)
        {
            await this.Player.InvokeViewPlugInAsync<IShowSkillAnimationPlugIn>(x => x.ShowSkillAnimationAsync(attacker, movedObject as IAttackable, TeleportTargetNumber, true)).ConfigureAwait(false);
        }
    }
}
