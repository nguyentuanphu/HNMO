// <copyright file="UnattendedLoopState.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>The running attack loop of one player (<see cref="AntiCheatEngine.EvaluateUnattendedLoop"/>): counters, no list.</summary>
public sealed class UnattendedLoopState
{
    /// <summary>Gets or sets when the loop started, in milliseconds; <c>null</c> when there is none.</summary>
    public long? LoopStartMs { get; set; }

    /// <summary>Gets or sets the time between the last two attacks, in milliseconds.</summary>
    public double? PreviousIntervalMs { get; set; }

    /// <summary>Gets or sets the attacks of the current group.</summary>
    public int Samples { get; set; }

    /// <summary>Gets or sets how many attacks of the current group broke the rhythm.</summary>
    public int IrregularSamples { get; set; }

    /// <summary>Starts again.</summary>
    /// <param name="startMs">The new start, or <c>null</c> for no loop.</param>
    public void Restart(long? startMs)
    {
        this.LoopStartMs = startMs;
        this.PreviousIntervalMs = null;
        this.Samples = 0;
        this.IrregularSamples = 0;
    }
}
