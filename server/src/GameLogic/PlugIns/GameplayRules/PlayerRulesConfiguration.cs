// <copyright file="PlayerRulesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Configuration for <see cref="PlayerRulesPlugIn"/>: what players may use, and how long they wait after they died.
/// </summary>
public sealed class PlayerRulesConfiguration
{
    /// <summary>The seconds until a killed player appears again, when the host changed nothing.</summary>
    public const int DefaultRespawnSeconds = 3;

    /// <summary>The highest number of seconds until a killed player appears again.</summary>
    public const int MaximumRespawnSeconds = 300;

    /// <summary>Gets or sets the seconds until a killed player appears again. Events and duels keep their own time.</summary>
    [Range(1, MaximumRespawnSeconds)]
    public int RespawnSeconds { get; set; } = DefaultRespawnSeconds;

    /// <summary>Gets or sets a value indicating whether the kill-streak EXP bonus is enabled for this realm (OFF by default).</summary>
    public bool KillStreakExpBonusEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the <c>/dismantle</c> command is enabled for this realm (OFF by default).</summary>
    public bool DismantleCommandEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the odd market price warning is enabled for this realm (OFF by default).</summary>
    public bool OddMarketPriceWarningEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the daily Chaos Castle / Arca Battle entry limit is enabled for this realm (OFF by default).</summary>
    public bool EventDailyLimitEnabled { get; set; }

    /// <summary>Gets or sets the daily Chaos Castle / Arca Battle entry limit per account (0 = no limit).</summary>
    [Range(0, 100)]
    public int EventDailyLimit { get; set; } = 6;

    /// <summary>
    /// Gets or sets the numbers of the skills which nobody can use. A skill of the master tree which strengthens one of
    /// them is off as well.
    /// </summary>
    public List<short> DisabledSkills { get; set; } = [];

    /// <summary>Gets or sets the quests which can't be started. A quest which a player has already started can be finished.</summary>
    public List<DisabledQuest> DisabledQuests { get; set; } = [];

    /// <summary>Gets the time until a killed player appears again.</summary>
    /// <returns>The time.</returns>
    public TimeSpan GetRespawnDelay() => TimeSpan.FromSeconds(Math.Clamp(this.RespawnSeconds, 1, MaximumRespawnSeconds));

    /// <summary>Determines whether nobody can use a skill.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if it or a skill which it strengthens is switched off.</returns>
    public bool IsOff(Skill skill)
    {
        if (this.DisabledSkills.Count == 0)
        {
            return false;
        }

        return this.DisabledSkills.Contains(skill.Number)
               || skill.GetBaseSkills().Any(s => this.DisabledSkills.Contains(s.Number));
    }

    /// <summary>Determines whether a quest can't be started.</summary>
    /// <param name="quest">The quest.</param>
    /// <returns><c>true</c>, if it's switched off.</returns>
    public bool IsOff(QuestDefinition quest)
        => this.DisabledQuests.Count > 0 && this.DisabledQuests.Contains(new DisabledQuest(quest.Group, quest.Number));
}
