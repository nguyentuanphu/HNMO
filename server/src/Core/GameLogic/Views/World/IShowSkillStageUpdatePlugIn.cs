// <copyright file="IShowSkillStageUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>Shows how far a skill is charged.</summary>
public interface IShowSkillStageUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows a stage.</summary>
    /// <param name="attacker">Who charges the skill.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="stageNumber">The stage.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateSkillStageAsync(IAttacker attacker, short skillNumber, byte stageNumber);
}
