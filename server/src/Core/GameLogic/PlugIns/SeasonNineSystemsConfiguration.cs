// <copyright file="SeasonNineSystemsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Configuration for <see cref="SeasonNineSystemsPlugIn"/>.</summary>
public class SeasonNineSystemsConfiguration
{
    /// <summary>Gets or sets a value indicating whether Season 9 systems are enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether systems apply only on Season 9 realms.</summary>
    public bool SeasonNineOnly { get; set; } = true;

    /// <summary>Gets or sets the master level cap enforced on Season 9 realms.</summary>
    public int MasterLevelMaxCap { get; set; } = 330;

    /// <summary>Gets or sets a value indicating whether Muun companion features are enabled.</summary>
    public bool MuunEnabled { get; set; } = true;

    /// <summary>Gets or sets the Muun evolution point multiplier.</summary>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public double MuunEvoPointMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets a value indicating whether strict Muun equip/upgrade conditions apply.</summary>
    public bool MuunStrictConditions { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Muun period expiration is enforced.</summary>
    public bool MuunEnforceDatePeriod { get; set; }

    /// <summary>Gets or sets the base Muun level-up energy cost.</summary>
    public int MuunLevelUpEnergyCost { get; set; } = 10;

    /// <summary>Gets or sets tiered Muun level-up energy costs.</summary>
    public IList<int> MuunLevelUpEnergyCosts { get; set; } = [10, 20, 30, 40];

    /// <summary>Gets or sets custom Muun pet definitions JSON object.</summary>
    public object? MuunPets { get; set; }

    /// <summary>Gets or sets custom Muun option definitions JSON object.</summary>
    public object? MuunOptions { get; set; }

    /// <summary>Gets or sets a value indicating whether Muun evolution stone exchange is enabled.</summary>
    public bool MuunExchangeEnabled { get; set; }

    /// <summary>Gets or sets evolution stones granted per Muun exchange.</summary>
    public int MuunExchangeEvolutionStones { get; set; } = 1;

    /// <summary>Gets or sets the Monica Muun exchange NPC number.</summary>
    public int MuunExchangeNpcNumber { get; set; } = 682;

    /// <summary>Gets or sets the Muun drop rate permille.</summary>
    public int MuunDropRatePermille { get; set; } = 50;

    /// <summary>Gets or sets a value indicating whether Pentagram and Errtel systems are enabled.</summary>
    public bool PentagramEnabled { get; set; } = true;

    /// <summary>Gets or sets the elemental damage multiplier.</summary>
    public double PentagramElementalDamageMultiplier { get; set; } = 1;

    /// <summary>Gets or sets the elemental advantage bonus percentage.</summary>
    public int PentagramElementalAdvantageBonusPct { get; set; } = 15;

    /// <summary>Gets or sets the Errtel mix success bonus percentage.</summary>
    public int PentagramErrtelMixBonusPct { get; set; }

    /// <summary>Gets or sets the Errtel extraction success bonus percentage.</summary>
    public int PentagramErrtelExtractBonusPct { get; set; }

    /// <summary>Gets or sets the Pentagram mix NPC number.</summary>
    public int PentagramMixNpcNumber { get; set; }

    /// <summary>Gets or sets the Pentagram drop chance.</summary>
    public int PentagramDropChance { get; set; }

    /// <summary>Gets or sets a value indicating whether Pentagrams can drop from monsters.</summary>
    public bool PentagramDropsOfMonsters { get; set; } = true;

    /// <summary>Gets or sets the Errtel drop chance.</summary>
    public int ErrtelDropChance { get; set; }

    /// <summary>Gets or sets the minimum monster level for Pentagram drops.</summary>
    public int PentagramDropMinimumMonsterLevel { get; set; } = 1;

    /// <summary>Gets or sets the Zen cost per Errtel level-up.</summary>
    public int ErrtelLevelUpZenPerLevel { get; set; } = 100_000;

    /// <summary>Gets or sets the base Errtel level-up success rate percentage.</summary>
    public int ErrtelLevelUpBaseRatePct { get; set; } = 90;

    /// <summary>Gets or sets the rate decrease per Errtel level step.</summary>
    public int ErrtelLevelUpRateStepPct { get; set; } = 5;

    /// <summary>Gets or sets the minimum Errtel level-up success rate percentage.</summary>
    public int ErrtelLevelUpMinimumRatePct { get; set; } = 40;

    /// <summary>Gets or sets the Zen cost for Errtel rank-up.</summary>
    public int ErrtelRankUpZen { get; set; } = 1_000_000;

    /// <summary>Gets or sets the Errtel rank-up success rate percentage.</summary>
    public int ErrtelRankUpRatePct { get; set; } = 60;

    /// <summary>Gets or sets the Zen cost for Errtel extraction.</summary>
    public int ErrtelExtractZen { get; set; } = 100_000;

    /// <summary>Gets or sets a value indicating whether Pentagram crafting materials are enabled.</summary>
    public bool PentagramMaterialsEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether monsters carry elemental affinities.</summary>
    public bool PentagramMonstersHaveElements { get; set; } = true;

    /// <summary>Gets or sets the Pentagram critical elemental damage bonus percentage.</summary>
    public int PentagramCriticalBonusPct { get; set; } = 10;

    /// <summary>Gets or sets configured monster elemental affinities.</summary>
    public IList<object> MonsterElements { get; set; } = [];

    /// <summary>Gets or sets configured Errtel option overrides.</summary>
    public IList<object> ErrtelOptions { get; set; } = [];

    /// <summary>Gets or sets configured Errtel extraction rate overrides.</summary>
    public IList<object> ErrtelExtractionRates { get; set; } = [];

    /// <summary>Gets or sets configured Errtel rank-up rules.</summary>
    public IList<object> ErrtelRankUps { get; set; } = [];

    /// <summary>Gets or sets configured Errtel level-up material rules.</summary>
    public IList<object> ErrtelLevelUpMaterials { get; set; } = [];

    /// <summary>Gets or sets configured Pentagram material drop rules.</summary>
    public IList<object> PentagramMaterialDrops { get; set; } = [];

    /// <summary>Gets or sets configured Pentagram mix rules.</summary>
    public IList<object> PentagramMixes { get; set; } = [];

    /// <summary>Gets or sets configured Pentagram grade rules.</summary>
    public IList<object> PentagramGrades { get; set; } = [];

    /// <summary>Gets or sets unknown or legacy configuration properties preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Gets or sets a value indicating whether Season 9 skill modifiers are active.</summary>
    public bool SeasonNineSkillsEnabled { get; set; } = true;

    /// <summary>Gets or sets the Shield Burn SD drain percentage.</summary>
    public int ShieldBurnSdPercent { get; set; } = 25;

    /// <summary>Gets or sets the Spell of Protection defense increase percentage.</summary>
    public int SpellOfProtectionDefensePct { get; set; } = 15;

    /// <summary>Gets or sets a value indicating whether the Season 9 minimap state is active.</summary>
    public bool SeasonNineMinimapEnabled { get; set; } = true;
}
