// <copyright file="PlayerRulesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.CastleSiege;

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

    /// <summary>Gets or sets a value indicating whether the <c>/dismantle</c> salvage command is enabled (OFF by default).</summary>
    public bool DismantleCommandEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether kills in quick succession give more experience (OFF by default).</summary>
    public bool KillStreakExperienceEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether a player is warned about a very low price in the own store (OFF by default).</summary>
    public bool LowStorePriceWarningEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether players can see their defeated players with <c>/pkcount</c> (OFF by default).</summary>
    public bool DefeatCountCommandEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the daily Chaos Castle / Arca Battle entry limit is enabled (OFF by default).</summary>
    public bool EventDailyLimitEnabled { get; set; }

    /// <summary>Gets or sets the daily Chaos Castle / Arca Battle entry limit per account (0 = no limit).</summary>
    [Range(0, 100)]
    public int EventDailyLimit { get; set; } = 6;

    /// <summary>The seven Castle Siege skills blocked outside a running siege when <see cref="AllowCastleSiegeSkillsOnOrdinaryMaps"/> is off.</summary>
    public static IReadOnlySet<short> CastleSiegeOnlySkillNumbers { get; } = new HashSet<short> { 44, 45, 46, 57, 73, 74, 269 };

    /// <summary>Gets or sets a value indicating whether Castle Siege skills (44, 45, 46, 57, 73, 74, 269) may be used on ordinary maps (OFF by default).</summary>
    public bool AllowCastleSiegeSkillsOnOrdinaryMaps { get; set; }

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

    /// <summary>Determines whether a skill is one of the seven Castle Siege-only skills (or a master strengthener of one).</summary>
    public static bool IsCastleSiegeSkill(Skill skill)
        => CastleSiegeOnlySkillNumbers.Contains(skill.Number)
           || skill.GetBaseSkills().Any(s => CastleSiegeOnlySkillNumbers.Contains(s.Number));

    /// <summary>
    /// Determines whether <paramref name="skill"/> is refused for <paramref name="player"/> because it is a Castle Siege skill
    /// used outside Valley of Loren (map 30) during a running siege while <see cref="AllowCastleSiegeSkillsOnOrdinaryMaps"/> is off
    /// (or on Classic, where these skills are not allowed).
    /// </summary>
    public bool IsRefusedCastleSiegeSkill(Skill skill, Player player, bool? siegeRunningOverride = null)
    {
        if (!IsCastleSiegeSkill(skill))
        {
            return false;
        }

        if (!ClassicRules.Active && this.AllowCastleSiegeSkillsOnOrdinaryMaps)
        {
            return false;
        }

        var isSiegeRunningHere = siegeRunningOverride
            ?? (player.CurrentMap?.Definition.Number == 30
                && CastleSiegeContextResolver.GetContext(player) is { CurrentState: CastleSiegeState.Start });
        return !isSiegeRunningHere;
    }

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
