// <copyright file="ClassicQuirksConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Classic;

using System.Text.Json.Serialization;

/// <summary>
/// Per-season Classic 0.97d nostalgia and quirks configuration persisted inside <c>hnmo-state.json</c>
/// under <c>classicQuirksConfig</c> (all flags <c>DEFAULT OFF</c>, zero database migrations).
/// </summary>
public sealed class ClassicQuirksConfig
{
    /// <summary>Initializes a new instance of the <see cref="ClassicQuirksConfig"/> class with all quirks disabled.</summary>
    public ClassicQuirksConfig()
    {
    }

    /// <summary>Gets or sets the configuration schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// Gets or sets a value indicating whether to remove the modern 50% cap on DW Soul Barrier / Mana Shield
    /// and apply the classic uncapped curve (bounded strictly below 100%).
    /// </summary>
    [JsonPropertyName("classicLegacyManaShield")]
    public bool ClassicLegacyManaShield { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to enable opt-in classic 0.97d agility-breakpoint quirk bands
    /// for attack speed, Evil Spirit, and Twisting Slash.
    /// </summary>
    [JsonPropertyName("classicAgilityBugSimulation")]
    public bool ClassicAgilityBugSimulation { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to raise the Classic item upgrade ceiling from +11 to +15
    /// and enable +15 glow visuals (defaults to <c>true</c> so existing 1.0.9 Classic servers keep +15).
    /// </summary>
    [JsonPropertyName("classicAllowPlus15Items")]
    public bool ClassicAllowPlus15Items { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to override the default Classic AutoPlay = OFF lock
    /// so Classic hosts can opt into MuHelper / AutoPlay.
    /// </summary>
    [JsonPropertyName("classicAllowMuHelperAutoPlay")]
    public bool ClassicAllowMuHelperAutoPlay { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to relax <c>ClassicRules</c> to allow 0.97p+ skills
    /// (Decay, Ice Storm, Nova) and DK Combo without unlocking later classes, Master Level, or maps &gt; 16.
    /// </summary>
    [JsonPropertyName("classicAllowPost097dSkillsAndCombo")]
    public bool ClassicAllowPost097dSkillsAndCombo { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to apply classic strict Chaos Machine and jewel rates
    /// by disabling modern Luck Charm and Chaos Assembly Protection Charm bonuses.
    /// </summary>
    [JsonPropertyName("classicStrictChaosMachineRates")]
    public bool ClassicStrictChaosMachineRates { get; set; }

    /// <summary>Creates a fresh default-OFF <see cref="ClassicQuirksConfig"/> instance.</summary>
    /// <returns>A new <see cref="ClassicQuirksConfig"/> with all toggles set to <see langword="false"/>.</returns>
    public static ClassicQuirksConfig CreateDefault() => new();

    /// <summary>Creates a shallow copy of this configuration.</summary>
    /// <returns>A cloned <see cref="ClassicQuirksConfig"/>.</returns>
    public ClassicQuirksConfig Clone() => new()
    {
        SchemaVersion = this.SchemaVersion,
        ClassicLegacyManaShield = this.ClassicLegacyManaShield,
        ClassicAgilityBugSimulation = this.ClassicAgilityBugSimulation,
        ClassicAllowPlus15Items = this.ClassicAllowPlus15Items,
        ClassicAllowMuHelperAutoPlay = this.ClassicAllowMuHelperAutoPlay,
        ClassicAllowPost097dSkillsAndCombo = this.ClassicAllowPost097dSkillsAndCombo,
        ClassicStrictChaosMachineRates = this.ClassicStrictChaosMachineRates,
    };
}

/// <summary>
/// Container document for deserializing <c>classicQuirksConfig</c> from per-season JSON settings.
/// </summary>
public sealed class ClassicQuirksSettingsDocument
{
    /// <summary>Initializes a new instance of the <see cref="ClassicQuirksSettingsDocument"/> class.</summary>
    public ClassicQuirksSettingsDocument()
    {
    }

    /// <summary>Gets or sets the Classic quirks configuration section.</summary>
    [JsonPropertyName("classicQuirksConfig")]
    public ClassicQuirksConfig ClassicQuirksConfig { get; set; } = new();
}
