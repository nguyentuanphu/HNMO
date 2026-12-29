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
    /// <summary>Skill number for Strike of Destruction, excluded as a combo finisher.</summary>
    public const int StrikeOfDestructionSkillNumber = 232;

    /// <summary>The longest total window from step 1 to completion of a combo.</summary>
    public static readonly TimeSpan MaximumPause = TimeSpan.FromSeconds(3);

    private readonly IClock _clock;
    private long _comboStartedAt;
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
    /// <returns>
    /// <c>true</c> if the skill completed a combo. After that, and after a skill which doesn't fit, the next combo starts from
    /// the beginning. A skill of step 1 which doesn't fit only ends the combo; it doesn't start the next one.
    /// </returns>
    public bool RegisterSkill(int skillNumber, int comboStepOrder)
    {
        var now = this._clock.GetTimestamp();
        var isInTime = Stopwatch.GetElapsedTime(this._comboStartedAt, now) <= MaximumPause;
        switch (this.Stage)
        {
            case ComboStage.Initial when comboStepOrder == 1:
                this._comboStartedAt = now;
                this.Stage = ComboStage.Skill1Used;
                return false;
            case ComboStage.Skill1Used when comboStepOrder == 2 && isInTime:
                this.Stage = ComboStage.Skill2Used;
                this._secondSkillNumber = skillNumber;
                return false;
            case ComboStage.Skill2Used when comboStepOrder == 2 && isInTime:
                this.Stage = ComboStage.Initial;
                return skillNumber != this._secondSkillNumber && skillNumber != StrikeOfDestructionSkillNumber;
            default:
                this.Stage = ComboStage.Initial;
                return false;
        }
    }
}
