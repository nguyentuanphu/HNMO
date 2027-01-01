// <copyright file="DifficultyPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Difficulty;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The difficulty of the server: one factor for each kind of rate, on top of what the host has set on the other pages.
/// The presets of the admin panel ("easy", "medium", "hard") set them.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DifficultyPlugIn_Name), Description = nameof(PlugInResources.DifficultyPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5F0B7C2E-8A41-4D9B-B7E3-60C19D24A8F5")]
public sealed class DifficultyPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<DifficultyConfiguration>,
    ISupportDefaultCustomConfiguration
{
    /// <summary>The first item level which the Chaos Machine makes.</summary>
    public const int FirstUpgradeLevel = 10;

    /// <summary>The numbers of the recipes of the Chaos Machine for +10 to +15; they are the same in every season.</summary>
    private static readonly short[] UpgradeRecipes = [3, 4, 22, 23, 49, 50];

    /// <inheritdoc />
    public DifficultyConfiguration? Configuration { get; set; }

    /// <summary>Gets the levels which the Chaos Machine makes.</summary>
    public static int UpgradeLevels => UpgradeRecipes.Length;

    /// <summary>Gets the factor of the experience.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The factor; 1, when nothing changes.</returns>
    public static float GetExperienceFactor(IGameContext? gameContext)
        => (float)FactorOf(Get(gameContext)?.ExperiencePercent, DifficultyConfiguration.MaximumExperiencePercent);

    /// <summary>Gets the factor of the item drops.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The factor.</returns>
    public static double GetItemDropFactor(IGameContext? gameContext) => FactorOf(Get(gameContext)?.ItemDropPercent);

    /// <summary>Gets the factor of the chance of jewels within the item drops.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The factor.</returns>
    public static double GetJewelDropFactor(IGameContext? gameContext) => FactorOf(Get(gameContext)?.JewelDropPercent);

    /// <summary>Gets the factor of the Zen of monsters.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The factor.</returns>
    public static double GetZenDropFactor(IGameContext? gameContext) => FactorOf(Get(gameContext)?.ZenDropPercent);

    /// <summary>Gets the Zen which an event gives.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="zen">The Zen in the settings of the event.</param>
    /// <returns>The Zen.</returns>
    public static int GetEventZen(IGameContext? gameContext, int zen) => Multiply(zen, FactorOf(Get(gameContext)?.EventZenPercent));

    /// <summary>Gets the Zen which a world boss gives.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="zen">The Zen in the settings of the boss.</param>
    /// <returns>The Zen.</returns>
    public static int GetBossZen(IGameContext? gameContext, int zen) => GetBossZen(Get(gameContext), zen);

    /// <summary>Gets the Zen which a world boss gives.</summary>
    /// <param name="settings">The difficulty; <c>null</c>, when it's switched off.</param>
    /// <param name="zen">The Zen in the settings of the boss.</param>
    /// <returns>The Zen.</returns>
    public static int GetBossZen(DifficultyConfiguration? settings, int zen) => Multiply(zen, FactorOf(settings?.BossZenPercent));

    /// <summary>Gets the success rate of a recipe of the Chaos Machine. Only the ones for +10 to +15 change.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="recipeNumber">The number of the recipe.</param>
    /// <param name="successRate">The success rate (0 to 100) without the difficulty.</param>
    /// <returns>The success rate (0 to 100).</returns>
    public static byte GetUpgradeRate(IGameContext? gameContext, short? recipeNumber, byte successRate)
    {
        if (successRate == 0 || recipeNumber is not { } number || Array.IndexOf(UpgradeRecipes, number) is not (>= 0 and var index)
            || Get(gameContext)?.UpgradePercents is not { } percents || index >= percents.Count)
        {
            return successRate;
        }

        return (byte)Math.Clamp((int)Math.Round(successRate * FactorOf(percents[index])), 1, 100);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new DifficultyConfiguration();

    private static DifficultyConfiguration? Get(IGameContext? gameContext)
        => gameContext?.FeaturePlugIns.GetPlugIn<DifficultyPlugIn>()?.Configuration;

    private static double FactorOf(int? percent, int maximum = DifficultyConfiguration.MaximumPercent)
        => Math.Clamp(percent ?? 100, DifficultyConfiguration.MinimumPercent, maximum) / 100.0;

    private static int Multiply(int zen, double factor) => zen <= 0 ? zen : (int)Math.Clamp(Math.Round(zen * factor), 1, int.MaxValue);
}
