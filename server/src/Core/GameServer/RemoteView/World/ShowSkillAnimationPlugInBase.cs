// <copyright file="ShowSkillAnimationPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;

/// <summary>
/// Shows skills which are used on somebody.
/// </summary>
/// <param name="player">The player who sees it.</param>
public abstract class ShowSkillAnimationPlugInBase(RemotePlayer player) : IShowSkillAnimationPlugIn
{
    private const short NovaStart = 58;

    private const short Combo = 59;

    /// <summary>Gets the player who sees it.</summary>
    protected RemotePlayer Player => player;

    /// <inheritdoc />
    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, Skill skill, bool effectApplied)
        => this.ShowSkillAnimationAsync(attacker, target, skill.Number, effectApplied);

    /// <inheritdoc />
    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, short skillNumber, bool effectApplied)
        => this.SendAsync((ushort)skillNumber, attacker.GetId(player), target.GetId(player), effectApplied);

    /// <inheritdoc />
    public virtual ValueTask ShowComboAnimationAsync(IAttacker attacker, IAttackable? target)
        => this.SendAsync((ushort)Combo, attacker.GetId(player), (target ?? (IIdentifiable)attacker).GetId(player), false);

    /// <inheritdoc />
    public virtual ValueTask ShowNovaStartAsync(IAttacker attacker) => this.ShowSkillAnimationAsync(attacker, null, NovaStart, false);

    /// <summary>Sends the packet.</summary>
    /// <param name="skill">The number of the skill.</param>
    /// <param name="attacker">Who uses it.</param>
    /// <param name="target">The target, or 0.</param>
    /// <param name="effectApplied">Whether its effect works on the target.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask SendAsync(ushort skill, ushort attacker, ushort target, bool effectApplied);
}
