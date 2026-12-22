// <copyright file="IQuestStepInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

/// <summary>
/// Shows a step of a quest.
/// </summary>
public interface IQuestStepInfoPlugIn : IViewPlugIn
{
    /// <summary>Shows the step.</summary>
    /// <param name="questGroup">The number of the group.</param>
    /// <param name="stepNumber">The number of the step.</param>
    /// <returns>The task.</returns>
    ValueTask ShowQuestStepInfoAsync(short questGroup, short stepNumber);
}
