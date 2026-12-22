// <copyright file="SkillCancellationTokenSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Threading;

/// <summary>Cancels a skill which is still running, and can name one more target for its last hit.</summary>
public class SkillCancellationTokenSource : CancellationTokenSource
{
    /// <summary>Gets the target which was named when the skill was cancelled.</summary>
    public ushort? ExplicitTargetId { get; private set; }

    /// <summary>Cancels the skill. The target is set before anybody hears of it.</summary>
    /// <param name="extraTarget">The number of the additional target, or <c>null</c>.</param>
    public void CancelWithExtraTarget(ushort? extraTarget)
    {
        this.ExplicitTargetId = extraTarget;
        this.Cancel();
    }
}
