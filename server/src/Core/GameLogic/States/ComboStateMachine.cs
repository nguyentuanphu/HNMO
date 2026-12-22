// <copyright file="ComboStateMachine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;

/// <summary>
/// Recognizes the combo of a knight: a skill of step 1, and then two different skills of step 2.
/// It isn't thread-safe.
/// </summary>
public sealed class ComboStateMachine
{
    /// <summary>The longest time between two skills of a combo.</summary>
    public static readonly TimeSpan MaximumPause = TimeSpan.FromSeconds(3);

    private readonly IClock _clock;
    private long _lastSkillAt;
    private int _secondSkillNumber;

    /// <summary>
    /// Initializes a new instance of the <see cref="ComboStateMachine"/> class.
    /// </summary>
    /// <param name="clock">The clock; by default the one of the operating system.</param>
    public ComboStateMachine(IClock? clock = null)
    {
        this._clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Gets the progress of the combo.</summary>
    public ComboStage Stage { get; private set; }

    /// <summary>Registers a used skill.</summary>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="comboStepOrder">The step of the skill in combos: 1, 2, or 0 if it isn't part of any.</param>
    /// <returns><c>true</c> if the skill completed a combo. The next one starts from the beginning.</returns>
    public bool RegisterSkill(int skillNumber, int comboStepOrder)
    {
        var now = this._clock.GetTimestamp();
        var stage = Stopwatch.GetElapsedTime(this._lastSkillAt, now) > MaximumPause ? ComboStage.Initial : this.Stage;
        this._lastSkillAt = now;
        this.Stage = (stage, comboStepOrder) switch
        {
            (_, 1) => ComboStage.Skill1Used,
            (ComboStage.Skill1Used, 2) => ComboStage.Skill2Used,
            _ => ComboStage.Initial,
        };

        if (this.Stage == ComboStage.Skill2Used)
        {
            this._secondSkillNumber = skillNumber;
        }

        return stage == ComboStage.Skill2Used && comboStepOrder == 2 && skillNumber != this._secondSkillNumber;
    }
}
