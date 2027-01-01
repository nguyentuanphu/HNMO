// <copyright file="SeasonNineSystemsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>
/// Configuration for <see cref="SeasonNineSystemsPlugIn"/>: Muun pets, Pentagram / Elemental combat,
/// Season 9 skills (618-621), 330-level Master Tree cap, and Season 9 Minimap overlay.
/// </summary>
public sealed class SeasonNineSystemsConfiguration
{
    /// <summary>Gets or sets a value indicating whether Season 9 gameplay systems are enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets a value kept for stored configurations. It changes nothing: the Season 9 systems only ever run in a
    /// Season 9 realm (<c>HNMO_SEASON=s9</c>), never in Season 6.3 or Arena.
    /// </summary>
    [System.ComponentModel.Browsable(false)]
    public bool SeasonNineOnly { get; set; } = true;

    /// <summary>Gets or sets configured Master Level cap applied when Season 9 systems are active (default 330).</summary>
    public short MasterLevelMaxCap { get; set; } = 330;

    /// <summary>Gets or sets a value indicating whether the Muun companion system (76 pets) is enabled.</summary>
    public bool MuunEnabled { get; set; } = true;

    /// <summary>Gets or sets Muun Energy Converter / evolution point multiplier (default 1.0).</summary>
    public double MuunEvoPointMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets a value indicating whether Muun map/hour/weekday conditions are enforced.</summary>
    public bool MuunStrictConditions { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Muun add-option period dates (<c>StartDate..EndDate</c>) are enforced (default false).</summary>
    public bool MuunEnforceDatePeriod { get; set; }

    /// <summary>
    /// Gets or sets the energy a Muun level up costs per current level, for levels without an entry in
    /// <see cref="MuunLevelUpEnergyCosts"/> (default 10; a stored configuration without the setting reads 0, which counts
    /// as the default).
    /// </summary>
    public int MuunLevelUpEnergyCost { get; set; } = 10;

    /// <summary>
    /// Gets or sets the energy of each Muun level up: entry 0 from level 1 to 2, entry 1 from 2 to 3, and so on. HNMO's
    /// defaults (10, 20, 30, 40: <see cref="MuunLevelUpEnergyCost"/> times the level) wait for the desktop client's
    /// values from the Season 9 pack.
    /// </summary>
    public List<int>? MuunLevelUpEnergyCosts { get; set; } = [10, 20, 30, 40];

    /// <summary>
    /// Gets or sets the Muun pets (item, rank, option, add option, evolved item). Empty: the built-in table of
    /// <see cref="SeasonNineSystemsCatalog.Muuns"/>, whose values wait for the desktop client's Season 9 pack.
    /// </summary>
    public List<SeasonNineSystemsCatalog.MuunSpec>? MuunPets { get; set; }

    /// <summary>
    /// Gets or sets the Muun options (stat type, values by level, condition). Empty: the built-in table of
    /// <see cref="SeasonNineSystemsCatalog.MuunOptions"/>, whose values wait for the desktop client's Season 9 pack.
    /// </summary>
    public List<SeasonNineSystemsCatalog.MuunOptionSpec>? MuunOptions { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Wizardry Stones can be exchanged for Muuns (default false: the table's
    /// pairing and the Evolution Stone amount wait for the owner, see <c>docs/audit/client-s6-s9-muun.md</c>).
    /// </summary>
    public bool MuunExchangeEnabled { get; set; }

    /// <summary>Gets or sets the Evolution Stones each Muun exchange gives besides the Muun (the table has no count; default 1).</summary>
    public int MuunExchangeEvolutionStones { get; set; } = 1;

    /// <summary>
    /// Gets or sets the NPC (monster definition number) who opens the Muun exchange when talked to (default 682, Monica of
    /// Elvenland, the client's Season 9 NPC for it); 0: no NPC. It only answers while <see cref="MuunExchangeEnabled"/> is on.
    /// </summary>
    public int MuunExchangeNpcNumber { get; set; } = 682;

    /// <summary>Gets or sets Muun drop rate from monsters in 1/10000 (default 0 = off; 1 = 0.01% = about 1 in 10,000 monsters).</summary>
    public int MuunDropRatePermille { get; set; }

    /// <summary>Gets or sets a value indicating whether the legacy untouched default (50) has been cleared to 0.</summary>
    [System.ComponentModel.Browsable(false)]
    public bool MuunDropRateDefaultCleared { get; set; }

    /// <summary>Clears the legacy untouched default <c>50</c> to <c>0</c> once so existing servers do not unexpectedly drop Muuns after updating.</summary>
    public void NormalizeLegacyMuunDropDefault()
    {
        if (this.MuunDropRateDefaultCleared || this.MuunDropRatePermille != 50)
        {
            return;
        }

        this.MuunDropRatePermille = 0;
        this.MuunDropRateDefaultCleared = true;
    }

    /// <summary>Gets or sets a value indicating whether the Pentagram / Elemental combat system is enabled.</summary>
    public bool PentagramEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Season 9 monsters have elemental affinities, defense, and elemental damage.</summary>
    public bool PentagramMonstersHaveElements { get; set; } = true;

    /// <summary>Gets or sets elemental damage scaling multiplier (default 1.0).</summary>
    public double PentagramElementalDamageMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets elemental affinity advantage bonus percentage (default 15%).</summary>
    public int PentagramElementalAdvantageBonusPct { get; set; } = 15;

    /// <summary>
    /// Gets or sets how much more damage a critical elemental hit does, in percent (default 20). The chance comes from a
    /// set option of some pentagrams; the client's data has no value for the damage, so this one is HNMO's own.
    /// </summary>
    public int PentagramCriticalBonusPct { get; set; } = 20;

    /// <summary>Gets or sets flat additive Errtel mix success bonus percentage (default 0).</summary>
    public int PentagramErrtelMixBonusPct { get; set; }

    /// <summary>Gets or sets flat additive Errtel extraction success bonus percentage (default 0).</summary>
    public int PentagramErrtelExtractBonusPct { get; set; }

    /// <summary>
    /// Gets or sets the NPC (monster definition number) at which errtels are mixed; 0: in any safe zone. HNMO's default
    /// until the Season 9 pack's value is known.
    /// </summary>
    public int PentagramMixNpcNumber { get; set; }

    /// <summary>
    /// Gets or sets the chance (n/10000) that any monster drops any pentagram; 0 (default): the monsters of
    /// <see cref="PentagramDropsOfMonsters"/> drop theirs.
    /// </summary>
    public int PentagramDropChance { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether certain monsters (Acheron, Debenter, Uruk Mountain and some bosses) drop
    /// certain pentagrams, as long as <see cref="PentagramDropChance"/> is 0.
    /// </summary>
    public bool PentagramDropsOfMonsters { get; set; } = true;

    /// <summary>Gets or sets the chance (n/10000) that a monster drops an errtel; 0 (default): no drops.</summary>
    public int ErrtelDropChance { get; set; }

    /// <summary>Gets or sets the lowest monster level which drops pentagrams and errtels.</summary>
    public int PentagramDropMinimumMonsterLevel { get; set; } = 1;

    /// <summary>Gets or sets the Zen of an errtel level-up, per level the errtel goes to (HNMO default).</summary>
    public int ErrtelLevelUpZenPerLevel { get; set; } = 100_000;

    /// <summary>Gets or sets the success rate (%) of an errtel level-up from level 0 (HNMO default).</summary>
    public int ErrtelLevelUpBaseRatePct { get; set; } = 90;

    /// <summary>Gets or sets how much the level-up success rate (%) falls per level (HNMO default).</summary>
    public int ErrtelLevelUpRateStepPct { get; set; } = 5;

    /// <summary>Gets or sets the lowest level-up success rate (%) (HNMO default).</summary>
    public int ErrtelLevelUpMinimumRatePct { get; set; } = 40;

    /// <summary>Gets or sets the Zen of an errtel rank-up (two errtels of the same kind, element and rank; HNMO default).</summary>
    public int ErrtelRankUpZen { get; set; } = 1_000_000;

    /// <summary>Gets or sets the success rate (%) of an errtel rank-up (HNMO default).</summary>
    public int ErrtelRankUpRatePct { get; set; } = 60;

    /// <summary>Gets or sets the Zen of taking an errtel out of a pentagram (HNMO default).</summary>
    public int ErrtelExtractZen { get; set; } = 100_000;

    /// <summary>Gets or sets the element of each monster (by monster definition number); a monster not listed has none.</summary>
    public List<PentagramMonsterElement> MonsterElements { get; set; } = [];

    /// <summary>Gets or sets the errtel options; empty: the built-in table (see docs/audit/s9-pentagram-design.md).</summary>
    public List<ErrtelOptionSetting> ErrtelOptions { get; set; } = [];

    /// <summary>Gets or sets the errtel extraction rates; empty: the built-in table.</summary>
    public List<ErrtelExtractionRateSetting> ErrtelExtractionRates { get; set; } = [];

    /// <summary>Gets or sets the pentagram grades (usable slots = grade + 2); empty: the built-in table.</summary>
    public List<PentagramGradeSetting> PentagramGrades { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the pentagram materials are in use: monsters drop them, the mixes at the mix
    /// NPC are open, and a level-up or a rank-up of an errtel needs them. Without them, these need just Zen and, for a
    /// rank-up, a second errtel.
    /// </summary>
    public bool PentagramMaterialsEnabled { get; set; } = true;

    /// <summary>Gets or sets the monsters which drop materials; empty: the built-in table.</summary>
    public List<PentagramMaterialDropSetting> PentagramMaterialDrops { get; set; } = [];

    /// <summary>Gets or sets the pentagram mixes; empty: the 18 built-in ones.</summary>
    public List<PentagramMixSetting> PentagramMixes { get; set; } = [];

    /// <summary>Gets or sets the materials of an errtel level-up; empty: the built-in ones.</summary>
    public List<PentagramMaterial> ErrtelLevelUpMaterials { get; set; } = [];

    /// <summary>
    /// Gets or sets what each errtel rank needs and opens; empty: the built-in table. A changed
    /// <see cref="ErrtelRankUpZen"/> or <see cref="ErrtelRankUpRatePct"/> counts for all ranks.
    /// </summary>
    public List<ErrtelRankUpSetting> ErrtelRankUps { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the 4 Season 9-only skills (618-621) are active.</summary>
    public bool SeasonNineSkillsEnabled { get; set; } = true;

    /// <summary>Gets or sets Shield-Burn (621) target SD reduction percentage (default 25%).</summary>
    public int ShieldBurnSdPercent { get; set; } = 25;

    /// <summary>Gets or sets Spell of Protection (618) defense bonus percentage (default 15%).</summary>
    public int SpellOfProtectionDefensePct { get; set; } = 15;

    /// <summary>Gets or sets a value indicating whether Season 9 Minimap markers are active for the web client.</summary>
    public bool SeasonNineMinimapEnabled { get; set; } = true;
}
