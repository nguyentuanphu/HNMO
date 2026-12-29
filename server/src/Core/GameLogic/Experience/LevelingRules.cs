// <copyright file="LevelingRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The settings of a realm which limit normal and master levels.
/// </summary>
public sealed record LevelingRules
{
    /// <summary>Initializes a new instance of the <see cref="LevelingRules"/> class.</summary>
    /// <param name="maximumLevel">The highest normal level.</param>
    /// <param name="maximumMasterLevel">The highest master level; 0 when there are none.</param>
    /// <param name="minimumMonsterLevelForMasterExperience">The lowest level of a monster which gives master experience.</param>
    /// <param name="effectiveMaximumLevel">The level at which normal experience stops, or <c>null</c> when it is the highest normal level.</param>
    /// <param name="preventExperienceOverflow">Whether one gain raises the normal level only once and loses the rest.</param>
    /// <exception cref="ArgumentOutOfRangeException">The effective maximum level is above the highest normal level.</exception>
    public LevelingRules(
        int maximumLevel,
        int maximumMasterLevel,
        int minimumMonsterLevelForMasterExperience,
        int? effectiveMaximumLevel = null,
        bool preventExperienceOverflow = false)
    {
        if (effectiveMaximumLevel > maximumLevel)
        {
            throw new ArgumentOutOfRangeException(
                nameof(effectiveMaximumLevel),
                effectiveMaximumLevel,
                $"The effective maximum level can't be above the maximum level {maximumLevel}.");
        }

        this.MaximumLevel = maximumLevel;
        this.MaximumMasterLevel = maximumMasterLevel;
        this.MinimumMonsterLevelForMasterExperience = minimumMonsterLevelForMasterExperience;
        this.EffectiveMaximumLevel = effectiveMaximumLevel ?? maximumLevel;
        this.PreventExperienceOverflow = preventExperienceOverflow;
    }

    /// <summary>Gets the highest normal level.</summary>
    public int MaximumLevel { get; }

    /// <summary>Gets the highest master level; 0 when there are none.</summary>
    public int MaximumMasterLevel { get; }

    /// <summary>Gets the lowest level of a monster which gives master experience.</summary>
    public int MinimumMonsterLevelForMasterExperience { get; }

    /// <summary>Gets the level at which normal experience stops. It's never above <see cref="MaximumLevel"/>.</summary>
    public int EffectiveMaximumLevel { get; }

    /// <summary>Gets a value indicating whether one gain raises the normal level only once and loses the rest.</summary>
    public bool PreventExperienceOverflow { get; }

    /// <summary>Gets the default limits of a realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="effectiveMaximumLevel">The level at which normal experience stops, or <c>null</c> when it is the highest normal level.</param>
    /// <param name="preventExperienceOverflow">Whether one gain raises the normal level only once and loses the rest.</param>
    /// <returns>The limits.</returns>
    public static LevelingRules ForRealm(RealmKind realm, int? effectiveMaximumLevel = null, bool preventExperienceOverflow = false)
    {
        var capabilities = Seasons.SeasonRegistry.Get(realm);
        return new(
            capabilities.MaximumNormalLevel,
            capabilities.DefaultMasterLevelCap,
            capabilities.MinimumMonsterLevelForMasterExperience,
            effectiveMaximumLevel,
            preventExperienceOverflow);
    }
}
