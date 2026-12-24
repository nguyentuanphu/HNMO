// <copyright file="BotStartupProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>How new bots begin.</summary>
/// <param name="MinimumLevel">The lowest level.</param>
/// <param name="MaximumLevel">The highest level. Low levels are more frequent.</param>
/// <param name="MaximumResets">The highest number of resets which a bot has already.</param>
/// <param name="StarterItemLevel">The level of the first items.</param>
/// <param name="EquipStarterArmor">Whether it has armor, too, and not only a weapon.</param>
public sealed record BotStartupProfile(int MinimumLevel, int MaximumLevel, int MaximumResets, byte StarterItemLevel, bool EquipStarterArmor)
{
    /// <summary>Gets the way in which new bots begin.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="maximumLevel">The highest level of the server.</param>
    /// <param name="maximumResets">The highest number of resets for new bots; 0 on a server without resets.</param>
    /// <returns>The profile.</returns>
    /// <remarks>Missing: how high the number of resets can be.</remarks>
    public static BotStartupProfile For(BotConfiguration settings, int maximumLevel, int maximumResets)
        => settings.StartAsFreshCharacters
            ? new(1, 1, 0, 0, false)
            : new(10, Math.Max(10, Math.Min(250, maximumLevel)), Math.Max(0, maximumResets), (byte)Math.Min(6, settings.GetEffectiveMaxWearItemLevel()), true);

    /// <summary>Draws the level of a new bot.</summary>
    /// <param name="random">The randomizer.</param>
    /// <returns>The level.</returns>
    public int GetLevel(IRandomizer random)
        => this.MinimumLevel == this.MaximumLevel
            ? this.MinimumLevel
            : this.MinimumLevel + (int)((this.MaximumLevel - this.MinimumLevel) * Math.Pow(random.NextInt(0, 1001) / 1000.0, 1.6));

    /// <summary>Draws the number of resets of a new bot.</summary>
    /// <param name="random">The randomizer.</param>
    /// <returns>The number.</returns>
    public int GetResets(IRandomizer random) => this.MaximumResets == 0 ? 0 : random.NextInt(0, this.MaximumResets + 1);
}
