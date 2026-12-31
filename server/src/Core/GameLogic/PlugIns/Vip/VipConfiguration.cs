// <copyright file="VipConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="VipPlugIn"/>.</summary>
public sealed class VipConfiguration
{
    /// <summary>Gets or sets a value indicating whether VIP membership features are enabled.</summary>
    [Display(Name = nameof(PlugInResources.VipConfiguration_Enabled_Name), Description = nameof(PlugInResources.VipConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether closing mode is active (new purchases refused; pending recovery and owed daily rewards still settle).</summary>
    public bool Closing { get; set; }

    /// <summary>Gets or sets a value indicating whether the VIP chat badge is shown.</summary>
    public bool ShowChatBadge { get; set; } = true;

    /// <summary>Gets or sets an optional IANA or Windows timezone identifier defining the host calendar day for daily bonus claims (defaults to UTC when unset).</summary>
    [MaxLength(128)]
    public string? HostTimeZoneId { get; set; }

    /// <summary>Gets or sets an optional cooldown applied when the host timezone changes between consecutive daily bonus claims (unset means no extra cooldown).</summary>
    public TimeSpan? CrossTimezoneDailyCooldown { get; set; }

    /// <summary>Gets or sets the JSON state file name.</summary>
    [MaxLength(260)]
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    /// <summary>Gets or sets configured VIP tier definitions.</summary>
    public List<VipLevelDefinition> Levels { get; set; } = CreateDefaultLevels();

    /// <summary>Validates configured tiers and offers for duplicate level IDs, duplicate durations, or invalid values.</summary>
    /// <returns>Validation error messages; empty when valid.</returns>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var levelIds = new HashSet<int>();

        foreach (var level in this.Levels)
        {
            if (level.LevelId <= 0)
            {
                errors.Add($"VIP level ID must be positive (got {level.LevelId}).");
            }
            else if (!levelIds.Add(level.LevelId))
            {
                errors.Add($"Duplicate VIP level ID: {level.LevelId}.");
            }

            if (level.DailyCoins < 0)
            {
                errors.Add($"VIP level {level.LevelId} has negative DailyCoins ({level.DailyCoins}).");
            }

            var daysSeen = new HashSet<int>();
            foreach (var offer in level.Offers)
            {
                if (offer.Days <= 0)
                {
                    errors.Add($"VIP level {level.LevelId} has non-positive offer duration ({offer.Days} days).");
                }
                else if (!daysSeen.Add(offer.Days))
                {
                    errors.Add($"VIP level {level.LevelId} has duplicate offer duration ({offer.Days} days).");
                }

                if (offer.Price < 0)
                {
                    errors.Add($"VIP level {level.LevelId} offer ({offer.Days} days) has negative price ({offer.Price}).");
                }
            }
        }

        if (this.CrossTimezoneDailyCooldown is { } cooldown && cooldown < TimeSpan.Zero)
        {
            errors.Add("CrossTimezoneDailyCooldown cannot be negative.");
        }

        return errors;
    }

    private static List<VipLevelDefinition> CreateDefaultLevels() =>
    [
        new()
        {
            LevelId = 1, NameEn = "Bronze", NameVi = "Đồng", ExperiencePercent = 5, ZenPercent = 5, DailyCoins = 10,
            Offers = [new() { Days = 7, Price = 100 }, new() { Days = 30, Price = 400 }, new() { Days = 90, Price = 1100 }],
        },
        new()
        {
            LevelId = 2, NameEn = "Silver", NameVi = "Bạc", ExperiencePercent = 10, ZenPercent = 10, DailyCoins = 20,
            Offers = [new() { Days = 7, Price = 200 }, new() { Days = 30, Price = 800 }, new() { Days = 90, Price = 2200 }],
        },
        new()
        {
            LevelId = 3, NameEn = "Gold", NameVi = "Vàng", ExperiencePercent = 15, ZenPercent = 15, DailyCoins = 30,
            Offers = [new() { Days = 7, Price = 300 }, new() { Days = 30, Price = 1200 }, new() { Days = 90, Price = 3300 }],
        },
    ];
}
