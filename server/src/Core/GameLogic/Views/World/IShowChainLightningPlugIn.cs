// <copyright file="IShowChainLightningPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.DataModel.Configuration;

/// <summary>Shows a lightning which jumps from target to target.</summary>
public interface IShowChainLightningPlugIn : IViewPlugIn
{
    /// <summary>Shows the lightning.</summary>
    /// <param name="attacker">Who uses the skill.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="targets">The targets in their order.</param>
    /// <returns>The task.</returns>
    ValueTask ShowLightningChainAnimationAsync(IAttacker attacker, Skill skill, IReadOnlyCollection<IAttackable> targets);
}
