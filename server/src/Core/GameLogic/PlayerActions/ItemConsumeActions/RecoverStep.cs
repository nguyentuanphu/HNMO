// <copyright file="RecoverStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>One of the steps in which a potion recovers its amount.</summary>
public class RecoverStep
{
    /// <summary>Gets or sets the waiting time before this step.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Gets or sets how much of the whole amount this step recovers, in percent.</summary>
    public int RecoverPercentage { get; set; }
}
