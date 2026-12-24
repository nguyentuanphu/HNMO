// <copyright file="ExperienceAward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Views.Character;

/// <summary>
/// Adds gained experience to characters and raises their levels.
/// </summary>
public sealed class ExperienceAward
{
    private readonly long[] _normalTable;
    private readonly long[] _masterTable;

    /// <summary>Initializes a new instance of the <see cref="ExperienceAward"/> class.</summary>
    /// <param name="rules">The level limits.</param>
    public ExperienceAward(LevelingRules rules)
    {
        this.Rules = rules;
        this._normalTable = ExperienceTables.CreateNormal(rules.MaximumLevel);
        this._masterTable = ExperienceTables.CreateMaster(rules.MaximumMasterLevel);
    }

    /// <summary>Gets the level limits.</summary>
    public LevelingRules Rules { get; }

    /// <summary>
    /// Determines whether a character gains master experience instead of normal experience. An effective
    /// maximum level below the maximum level isn't enough for it.
    /// </summary>
    /// <param name="rules">The level limits.</param>
    /// <param name="state">The character.</param>
    /// <returns><c>true</c> for master experience.</returns>
    public static bool IsMasterExperience(LevelingRules rules, LevelingState state)
    {
        return state.IsMasterClass && state.Level >= rules.MaximumLevel;
    }

    /// <summary>Gets the experience which a character needs for its next level.</summary>
    /// <param name="level">The present level.</param>
    /// <returns>The whole experience. Above the highest level it doesn't grow any more.</returns>
    public long GetExperienceOfNextLevel(int level) => this._normalTable[Math.Clamp(level + 1, 0, this._normalTable.Length - 1)];

    /// <summary>Gets the master experience which a character needs for its next master level.</summary>
    /// <param name="masterLevel">The present master level.</param>
    /// <returns>The whole master experience. Above the highest master level it doesn't grow any more.</returns>
    public long GetMasterExperienceOfNextLevel(int masterLevel) => this._masterTable[Math.Clamp(masterLevel + 1, 0, this._masterTable.Length - 1)];

    /// <summary>Gets the experience with which a level begins.</summary>
    /// <param name="level">The level, which must exist.</param>
    /// <param name="isMaster">If set to <c>true</c>, it's a master level.</param>
    /// <returns>The whole experience.</returns>
    public long GetExperienceOfLevel(int level, bool isMaster) => (isMaster ? this._masterTable : this._normalTable)[level];

    /// <summary>Adds experience of the kind which the character currently gains.</summary>
    /// <param name="state">The character.</param>
    /// <param name="experience">
    /// The gained experience. A negative value lowers master experience, but it doesn't change normal experience.
    /// </param>
    /// <param name="monsterLevel">The level of the killed monster, or <c>null</c> when the experience isn't from a kill.</param>
    /// <returns>The result.</returns>
    public LevelingProgress Add(LevelingState state, int experience, float? monsterLevel)
    {
        return IsMasterExperience(this.Rules, state)
            ? this.AddMaster(state, experience, monsterLevel)
            : this.AddNormal(state, Math.Max(experience, 0));
    }

    /// <summary>Takes a share of the experience which lies between the present and the next level. The level stays.</summary>
    /// <param name="state">The character.</param>
    /// <param name="percentage">The percentage.</param>
    /// <returns>The character afterwards. On its highest level it loses nothing.</returns>
    public LevelingState Lose(LevelingState state, double percentage)
    {
        var isMaster = IsMasterExperience(this.Rules, state);
        var (level, maximum, experience, table) = isMaster
            ? (state.MasterLevel, this.Rules.MaximumMasterLevel, state.MasterExperience, this._masterTable)
            : (state.Level, this.Rules.MaximumLevel, state.Experience, this._normalTable);
        if (level >= maximum || percentage <= 0)
        {
            return state;
        }

        // Whoever has less than the level needs, for example after a change of the tables, isn't given any.
        var start = table[level];
        var lost = (long)((table[level + 1] - start) * percentage / 100);
        var left = Math.Min(experience, Math.Max(experience - lost, start));
        return isMaster ? state with { MasterExperience = left } : state with { Experience = left };
    }

    private static LevelingProgress Nothing(ExperienceType reason, LevelingState state, long gained) => new(reason, state, 0, Math.Max(gained, 0), 0, 0);

    private LevelingProgress AddNormal(LevelingState state, long gained)
    {
        if (state.Level >= this.Rules.EffectiveMaximumLevel)
        {
            return Nothing(ExperienceType.MaxLevelReached, state, gained);
        }

        var level = state.Level;
        var experience = state.Experience;
        var remaining = gained;
        var canRise = true;
        while (canRise && remaining > 0)
        {
            // Reaching the needed experience exactly doesn't raise the level yet.
            var missing = this._normalTable[level + 1] - experience;
            var rises = remaining > missing;
            var added = rises ? missing : remaining;
            experience += added;
            remaining -= added;
            level += rises ? 1 : 0;
            canRise = !this.Rules.PreventExperienceOverflow && level < this.Rules.EffectiveMaximumLevel;
        }

        var gainedLevels = level - state.Level;
        return new(
            ExperienceType.Normal,
            state with { Level = level, Experience = experience },
            gained - remaining,
            remaining,
            gainedLevels,
            gainedLevels * (int)state.PointsPerLevelUp);
    }

    private LevelingProgress AddMaster(LevelingState state, long gained, float? monsterLevel)
    {
        if (state.MasterLevel >= this.Rules.MaximumMasterLevel)
        {
            return Nothing(ExperienceType.MaxMasterLevelReached, state, gained);
        }

        if (monsterLevel < this.Rules.MinimumMonsterLevelForMasterExperience)
        {
            return Nothing(ExperienceType.MonsterLevelTooLowForMasterExperience, state, gained);
        }

        // One gain raises the master level at most once. What is above the needed experience is lost.
        var missing = this._masterTable[state.MasterLevel + 1] - state.MasterExperience;
        var rises = gained > missing;
        var added = rises ? missing : gained;
        return new(
            ExperienceType.Master,
            state with { MasterLevel = state.MasterLevel + (rises ? 1 : 0), MasterExperience = state.MasterExperience + added },
            added,
            gained - added,
            rises ? 1 : 0,
            rises ? (int)state.MasterPointsPerLevelUp : 0);
    }
}
