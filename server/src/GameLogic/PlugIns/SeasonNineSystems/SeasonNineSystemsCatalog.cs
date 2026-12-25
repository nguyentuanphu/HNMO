// <copyright file="SeasonNineSystemsCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.Collections.Generic;

/// <summary>
/// Canonical Season 9 Muun pet and Pentagram/Errtel definitions sourced from the Season 9 desktop client tables.
/// </summary>
public static class SeasonNineSystemsCatalog
{
    /// <summary>Muun companion definition.</summary>
    public readonly record struct MuunSpec(
        int Id,
        byte ItemGroup,
        short ItemNumber,
        byte MuunType,
        byte MaxRank,
        int OptionIndex,
        byte AddOptionType,
        int AddOptionValue,
        int EvolutionItemGroup,
        short EvolutionItemNumber,
        int SkillDelayMs,
        string Name,
        string StartDate = "",
        string EndDate = "");

    /// <summary>
    /// One Muun exchange (client table <c>MuunExchange.bmd</c>): <see cref="WizardryStones"/> Wizardry Stones (13:240) for
    /// the Muun <see cref="ResultGroup"/>:<see cref="ResultNumber"/>, together with the Evolution Stone
    /// <see cref="RewardGroup"/>:<see cref="RewardNumber"/>.
    /// </summary>
    public readonly record struct MuunExchangeSpec(
        int Index,
        int WizardryStones,
        byte ResultGroup,
        short ResultNumber,
        byte RewardGroup,
        short RewardNumber,
        string Name);

    /// <summary>Muun option scaling &amp; condition definition.</summary>
    public readonly record struct MuunOptionSpec(
        int Index,
        int OptionType,
        int ValueEvolved,
        int ValueLv1,
        int ValueLv2,
        int ValueLv3,
        int ValueLv4,
        int ValueLv5,
        int ConditionType,
        int ConditionValue1,
        int ConditionValue2,
        string Name);

    /// <summary>Pentagram item option slot linkage.</summary>
    public readonly record struct PentagramSpec(
        byte ItemGroup,
        short ItemNumber,
        byte Grade,
        int OptionNum1,
        int OptionNum2,
        int OptionNum3,
        string Name);

    /// <summary>Errtel socket bonus definition across levels 0..10 with exact level values and upgrade rates.</summary>
    public readonly record struct ErrtelOptionSpec(
        int Index,
        byte ItemGroup,
        short ItemNumber,
        byte Rank,
        int OptionNum,
        int OptionRate,
        int ValueLv0,
        int ValueLv5,
        int ValueLv10,
        string Name,
        int[] Values,
        int[] MixRates);

    /// <summary>Errtel extraction base success rate (n/10000) by rank and level.</summary>
    public readonly record struct ErrtelExtractRateSpec(int Id, byte Rank, byte Level, int RateOutOf10000);

    /// <summary>Pentagram / Errtel mix recipe from PentagramMixNeedSource.bmd.</summary>
    public readonly record struct PentagramMixSpec(
        byte Category,
        int RecipeId,
        int RateOutOf10000,
        int Zen,
        byte RequiredLevel,
        byte Flag21,
        byte Flag22,
        string Materials);

    /// <summary>Pentagram combo option definition from PentagramOption_eng.bmd.</summary>
    public readonly record struct PentagramComboOptionSpec(
        int OptionNum,
        string Name,
        IReadOnlyList<PentagramComboRequirement> Requirements);

    /// <summary>
    /// One condition of a pentagram combo option: an errtel of this kind whose option of this rank has at least this
    /// level. The client's file counts the kinds from 0 (12/221) and marks an unused condition with 255.
    /// </summary>
    public readonly record struct PentagramComboRequirement(
        short ErrtelNumber,
        byte Rank,
        byte Level);

    /// <summary>Gets all 76 Season 9 Muun pet definitions.</summary>
    public static IReadOnlyList<MuunSpec> Muuns { get; } =
    [
        new(0, 13, 212, 1, 3, 0, 1, 10, 13, 213, 0, "Luki", "2013-08-01", "2013-09-14"),
        new(1, 13, 213, 1, 3, 0, 1, 10, -1, -1, 0, "Luki (Evolved)", "2013-08-01", "2013-09-14"),
        new(28, 13, 214, 1, 3, 9, 1, 15, 13, 215, 0, "Tony", "2013-12-10", "2014-01-11"),
        new(29, 13, 215, 1, 3, 9, 1, 15, -1, -1, 0, "Tony (Evolved)", "2013-12-10", "2014-01-11"),
        new(2, 13, 216, 1, 2, 1, 1, 5, 13, 217, 0, "Nymph", "2013-08-01", "2013-09-14"),
        new(3, 13, 217, 1, 2, 1, 1, 5, -1, -1, 0, "Nymph (Evolved)", "2013-08-01", "2013-09-14"),
        new(4, 13, 218, 1, 1, 2, 1, 5, 13, 219, 0, "Safi", "2013-08-01", "2013-09-14"),
        new(5, 13, 219, 1, 1, 2, 1, 5, -1, -1, 0, "Safi (Evolved)", "2013-08-01", "2013-09-14"),
        new(6, 13, 223, 1, 4, 3, 1, 20, 13, 224, 0, "William", "2013-09-12", "2013-10-19"),
        new(7, 13, 224, 1, 4, 3, 1, 20, -1, -1, 0, "William (Evolved)", "2013-09-12", "2013-10-19"),
        new(8, 13, 225, 1, 2, 4, 1, 5, 13, 226, 0, "Paul", "2013-09-12", "2013-10-19"),
        new(9, 13, 226, 1, 2, 4, 1, 5, -1, -1, 0, "Paul (Evolved)", "2013-09-12", "2013-10-19"),
        new(10, 13, 227, 1, 2, 5, 1, 5, 13, 228, 0, "Chiron", "2013-09-12", "2013-10-19"),
        new(11, 13, 228, 1, 2, 5, 1, 5, -1, -1, 0, "Chiron (Evolved)", "2013-09-12", "2013-10-19"),
        new(30, 13, 229, 1, 4, 14, 1, 20, 13, 230, 0, "Wooparoo", "2014-11-05", "2014-12-09"),
        new(31, 13, 230, 1, 4, 14, 1, 20, -1, -1, 0, "Wooparoo (Evolved)", "2014-11-05", "2014-12-09"),
        new(14, 13, 231, 4, 3, 11, 1, 15, 13, 232, 0, "Tibetton", "2014-01-09", "2014-03-09"),
        new(15, 13, 232, 4, 3, 11, 1, 15, -1, -1, 0, "Tibetton (Evolved)", "2014-01-09", "2014-03-09"),
        new(16, 13, 233, 1, 4, 6, 1, 20, 13, 234, 0, "Witch", "2013-10-17", "2013-11-16"),
        new(17, 13, 234, 1, 4, 6, 1, 20, -1, -1, 0, "Witch (evolved)", "2013-10-17", "2013-11-16"),
        new(18, 13, 235, 1, 2, 7, 1, 5, 13, 236, 0, "Skull", "2013-10-17", "2013-11-16"),
        new(19, 13, 236, 1, 2, 7, 1, 5, -1, -1, 0, "Skull (evolved)", "2013-10-17", "2013-11-16"),
        new(20, 13, 237, 1, 2, 8, 1, 5, 13, 238, 0, "Pumpy", "2013-10-17", "2013-11-16"),
        new(21, 13, 238, 1, 2, 8, 1, 5, -1, -1, 0, "Pumpy (evolved)", "2013-10-17", "2013-11-16"),
        new(22, 13, 241, 1, 4, 10, 1, 20, 13, 242, 0, "Savath", "2013-12-10", "2014-01-11"),
        new(23, 13, 242, 1, 4, 10, 1, 20, -1, -1, 0, "Savath (Evolved)", "2013-12-10", "2014-01-11"),
        new(24, 13, 243, 1, 2, 13, 3, 2, 13, 244, 10000, "Lycan", "2013-12-10", "2014-01-11"),
        new(25, 13, 244, 1, 2, 13, 3, 2, -1, -1, 10000, "Lycan (Evolved)", "2013-12-10", "2014-01-11"),
        new(26, 13, 245, 1, 2, 12, 1, 5, 13, 246, 0, "Torby", "2013-12-10", "2014-01-11"),
        new(27, 13, 246, 1, 2, 12, 1, 5, -1, -1, 0, "Torby (Evolved)", "2013-12-10", "2014-01-11"),
        new(32, 13, 252, 1, 2, 15, 1, 5, 13, 253, 0, "Seiren", "2014-11-05", "2014-12-09"),
        new(33, 13, 253, 1, 2, 15, 1, 5, -1, -1, 0, "Seiren (Evolved)", "2014-11-05", "2014-12-09"),
        new(34, 13, 254, 1, 2, 16, 3, 2, 13, 255, 10000, "Behemoth", "2014-11-05", "2014-12-09"),
        new(35, 13, 255, 1, 2, 16, 3, 2, -1, -1, 10000, "Behemoth (Evolved)", "2014-11-05", "2014-12-09"),
        new(36, 13, 256, 1, 4, 24, 1, 20, 13, 257, 0, "Loggle", "2015-02-03", "2015-03-03"),
        new(37, 13, 257, 1, 4, 24, 1, 20, -1, -1, 0, "Loggle (Evolved)", "2015-02-03", "2015-03-03"),
        new(38, 13, 258, 1, 2, 23, 1, 5, 13, 259, 0, "Mino", "2015-02-03", "2015-03-03"),
        new(39, 13, 259, 1, 2, 23, 1, 5, -1, -1, 0, "Mino (Evolved)", "2015-02-03", "2015-03-03"),
        new(40, 13, 260, 1, 2, 25, 3, 2, 13, 261, 10000, "Hound", "2015-02-03", "2015-03-03"),
        new(41, 13, 261, 1, 2, 25, 3, 2, -1, -1, 10000, "Hound (Evolved)", "2015-02-03", "2015-03-03"),
        new(42, 13, 262, 1, 4, 17, 1, 20, 13, 263, 0, "Trive", "2014-12-03", "2015-01-06"),
        new(43, 13, 263, 1, 4, 17, 1, 20, -1, -1, 0, "Trive (Evolved)", "2014-12-03", "2015-01-06"),
        new(44, 13, 264, 1, 2, 19, 1, 5, 13, 265, 0, "Vogan", "2014-12-03", "2015-01-06"),
        new(45, 13, 265, 1, 2, 19, 1, 5, -1, -1, 0, "Vogan (Evolved)", "2014-12-03", "2015-01-06"),
        new(46, 13, 266, 1, 2, 18, 3, 2, 13, 267, 10000, "Cyclop", "2014-12-03", "2015-01-06"),
        new(47, 13, 267, 1, 2, 18, 3, 2, -1, -1, 10000, "Cyclop (Evolved)", "2014-12-03", "2015-01-06"),
        new(48, 13, 270, 1, 4, 20, 1, 20, 13, 271, 0, "Bonf", "2014-12-23", "2015-02-03"),
        new(49, 13, 271, 1, 4, 20, 1, 20, -1, -1, 0, "Bonf (Evolved)", "2014-12-23", "2015-02-03"),
        new(50, 13, 272, 1, 2, 21, 1, 5, 13, 273, 0, "Hawk", "2014-12-23", "2015-02-03"),
        new(51, 13, 273, 1, 2, 21, 1, 5, -1, -1, 0, "Hawk (Evolved)", "2014-12-23", "2015-02-03"),
        new(52, 13, 274, 1, 2, 22, 3, 2, 13, 275, 10000, "Muty", "2014-12-23", "2015-02-03"),
        new(53, 13, 275, 1, 2, 22, 3, 2, -1, -1, 10000, "Muty (Evolved)", "2014-12-23", "2015-02-03"),
        new(54, 13, 278, 1, 4, 26, 1, 20, 13, 279, 0, "Mantis", "2015-03-03", "2015-03-31"),
        new(55, 13, 279, 1, 4, 26, 1, 20, -1, -1, 0, "Mantis (Evolved)", "2015-03-03", "2015-03-31"),
        new(56, 13, 280, 1, 2, 27, 1, 5, 13, 281, 0, "Scolpy", "2015-03-03", "2015-03-31"),
        new(57, 13, 281, 1, 2, 27, 1, 5, -1, -1, 0, "Scolpy (Evolved)", "2015-03-03", "2015-03-31"),
        new(58, 13, 282, 1, 2, 28, 3, 2, 13, 283, 10000, "Chafer", "2015-03-03", "2015-03-31"),
        new(59, 13, 283, 1, 2, 28, 3, 2, -1, -1, 10000, "Chafer (Evolved)", "2015-03-03", "2015-03-31"),
        new(66, 13, 290, 1, 4, 32, 1, 20, 13, 291, 0, "Cosplay Girl", "2014-06-12", "2014-07-13"),
        new(67, 13, 291, 1, 4, 32, 1, 20, -1, -1, 0, "Cosplay Girl (Evolved)", "2014-06-12", "2014-07-13"),
        new(68, 13, 292, 1, 2, 33, 1, 5, 13, 293, 0, "Cheer Girl", "2014-06-12", "2014-07-13"),
        new(69, 13, 293, 1, 2, 33, 1, 5, -1, -1, 0, "Cheer Girl (Evolved)", "2014-06-12", "2014-07-13"),
        new(70, 13, 294, 1, 2, 34, 3, 2, 13, 295, 10000, "Sporty Girl", "2014-06-12", "2014-07-13"),
        new(71, 13, 295, 1, 2, 34, 3, 2, -1, -1, 10000, "Sporty Girl (Evolved)", "2014-06-12", "2014-07-13"),
        new(72, 13, 296, 1, 4, 24, 1, 20, 13, 297, 0, "Baal", "2014-07-03", "2014-08-03"),
        new(73, 13, 297, 1, 4, 24, 1, 20, -1, -1, 0, "Baal (Evolved)", "2014-07-03", "2014-08-03"),
        new(74, 13, 298, 1, 2, 35, 1, 5, 13, 299, 0, "Gaap", "2014-07-03", "2014-08-03"),
        new(75, 13, 299, 1, 2, 35, 1, 5, -1, -1, 0, "Gaap (Evolved)", "2014-07-03", "2014-08-03"),
        new(76, 13, 300, 1, 2, 25, 3, 2, 13, 301, 10000, "Taaf", "2014-07-03", "2014-08-03"),
        new(77, 13, 301, 1, 2, 25, 3, 2, -1, -1, 10000, "Taaf (Evolved)", "2014-07-03", "2014-08-03"),
        new(82, 13, 302, 1, 2, 28, 3, 2, 13, 303, 10000, "Frozen", "2014-08-07", "2014-09-07"),
        new(83, 13, 303, 1, 2, 28, 3, 2, -1, -1, 10000, "Frozen(Evolved)", "2014-08-07", "2014-09-07"),
        new(80, 13, 304, 1, 2, 36, 1, 5, 13, 305, 0, "Loor", "2014-08-07", "2014-09-07"),
        new(81, 13, 305, 1, 2, 36, 1, 5, -1, -1, 0, "Loor(Evolved)", "2014-08-07", "2014-09-07"),
        new(78, 13, 306, 1, 4, 26, 1, 20, 13, 307, 0, "Purssil", "2014-08-07", "2014-09-07"),
        new(79, 13, 307, 1, 4, 26, 1, 20, -1, -1, 0, "Purssil(Evolved)", "2014-08-07", "2014-09-07"),
    ];

    /// <summary>
    /// Gets the Muun exchanges, by row of the client's <c>MuunExchange.bmd</c> (3 requirement rows: 2, 2 and 3 Wizardry Stones;
    /// 3 exchange rows: Scolpy, Chafer, Mantis; see <c>docs/audit/data/client-s9/muun_exchange.csv</c>). The pairing by
    /// row index and the Evolution Stone being a reward are read from that table's layout and wait for the owner's check.
    /// </summary>
    public static IReadOnlyList<MuunExchangeSpec> MuunExchanges { get; } =
    [
        new(0, 2, 13, 280, 13, 211, "Scolpy"),
        new(1, 2, 13, 282, 13, 211, "Chafer"),
        new(2, 3, 13, 278, 13, 211, "Mantis"),
    ];

    /// <summary>Gets all 37 Season 9 Muun option scaling definitions.</summary>
    public static IReadOnlyList<MuunOptionSpec> MuunOptions { get; } =
    [
        new(0, 2, 38, 22, 26, 30, 34, 0, 3, 18, 24, "Increase Defense +%d"),
        new(1, 1, 8, 2, 4, 6, 0, 0, 1, 56, -1, "Increase Attack Power/Mana/Curse Spells +%d"),
        new(2, 4, 6, 2, 4, 0, 0, 0, 2, 1, 200, "Increase Critical Damage +%d"),
        new(3, 1, 24, 14, 16, 18, 20, 22, 4, 71, -1, "Increase Attack Power/Mana/Curse Spells +%d"),
        new(4, 3, 10, 4, 6, 8, 0, 0, 3, 1, 12, "Increase Excellent Damage +%d"),
        new(5, 3, 8, 2, 4, 6, 0, 0, 3, 13, 24, "Increase Excellent Damage +%d"),
        new(6, 7, 24, 14, 16, 18, 20, 22, 4, 71, -1, "Increase Maximum Attack Power/Mana/Curse Spells +%d"),
        new(7, 4, 8, 2, 4, 6, 0, 0, 2, 201, 750, "Increase Critical Damage +%d"),
        new(8, 4, 8, 2, 4, 6, 0, 0, 2, 1, 200, "Increase Critical Damage +%d"),
        new(9, 3, 21, 9, 12, 15, 18, 0, 4, 56, -1, "Increase Excellent Damage +%d"),
        new(10, 3, 38, 23, 26, 29, 32, 35, 4, 71, -1, "Increase Excellent Damage +%d"),
        new(11, 1, 14, 6, 8, 10, 12, 0, 3, 13, 24, "Increase Attack Power/Mana/Curse Spells +%d"),
        new(12, 2, 14, 2, 6, 10, 0, 0, 2, 1, 200, "Increase Defense +%d"),
        new(13, 50, 10, 4, 6, 8, 0, 0, 3, 13, 24, "Attack Skill (%dLevel)"),
        new(14, 1, 24, 14, 16, 18, 20, 22, 4, 71, -1, "Increase Attack Power/Mana/Curse Spells +%d"),
        new(15, 7, 8, 2, 4, 6, 0, 0, 2, 1, 300, "Increase Maximum Attack Power/Mana/Curse Spells +%d"),
        new(16, 50, 10, 4, 6, 8, 0, 0, 4, 56, -1, "Attack Skill (%dLevel)"),
        new(17, 7, 24, 14, 16, 18, 20, 22, 4, 71, -1, "Increase Maximum Attack Power/Mana/Curse Spells +%d"),
        new(18, 50, 10, 4, 6, 8, 0, 0, 2, 201, 750, "Attack Skill (%dLevel)"),
        new(19, 1, 8, 2, 4, 6, 0, 0, 4, 56, -1, "Increase Attack Power/Mana/Curse Spells +%d"),
        new(20, 5, 19, 9, 11, 13, 15, 17, 4, 71, -1, "Increase Skill Attack Power +%d"),
        new(21, 5, 8, 2, 4, 6, 0, 0, 4, 56, -1, "Increase Skill Attack Power +%d"),
        new(22, 50, 10, 4, 6, 8, 0, 0, 3, 13, 24, "Attack Skill (%dLevel)"),
        new(23, 10, 8, 2, 4, 6, 0, 0, 4, 60, -1, "Increases Excellent Damage +%d (non-PVP)"),
        new(24, 8, 24, 14, 16, 18, 20, 22, 4, 79, -1, "Increases Attack Power/Magical Damage/Curse by +%d (non-PVP)"),
        new(25, 53, 10, 4, 6, 8, 0, 0, 2, 201, 750, "Attack Skill (Level %d) (non-PVP)"),
        new(26, 14, 24, 14, 16, 18, 20, 22, 4, 79, -1, "Increases MAX Attack Power/Magical Damage/Curse by +%d (non-PVP)"),
        new(27, 14, 8, 2, 4, 6, 0, 0, 3, 13, 24, "Increases MAX Attack Power/Magical Damage/Curse by +%d (non-PVP)"),
        new(28, 53, 10, 4, 6, 8, 0, 0, 4, 60, -1, "Attack Skill (Level %d) (non-PVP)"),
        new(29, 1, 22, 14, 16, 18, 20, 0, 4, 60, -1, "Increases Attack Power/Magical Damage/Curse by +%d"),
        new(30, 5, 17, 9, 11, 13, 15, 0, 4, 71, -1, "Increases Skill Damage +%d"),
        new(31, 3, 35, 23, 26, 29, 32, 0, 3, 13, 24, "Increases Excellent Damage +%d"),
        new(32, 12, 19, 9, 11, 13, 15, 17, 4, 79, -1, "Increases Skill Damage by +%d (non-PVP)"),
        new(33, 8, 8, 2, 4, 6, 0, 0, 2, 201, 750, "Increases Attack Power/Magical Damage/Curse by +%d (non-PVP)"),
        new(34, 53, 10, 4, 6, 8, 0, 0, 3, 13, 24, "Attack Skill (Level %d) (non-PVP)"),
        new(35, 11, 8, 2, 4, 6, 0, 0, 4, 60, -1, "Increases Critical Damage Chance +%d (non-PVP)"),
        new(36, 12, 8, 2, 4, 6, 0, 0, 3, 13, 24, ""),
    ];

    /// <summary>Gets all 15 Season 9 Pentagram item definitions.</summary>
    public static IReadOnlyList<PentagramSpec> Pentagrams { get; } =
    [
        new(12, 200, 1, 0, 0, 0, "Muren's Book of Magic"),
        new(12, 201, 1, 0, 0, 0, "Scroll of Etramu"),
        new(12, 202, 1, 0, 0, 0, "Lorencia Knights' Iron Shield"),
        new(12, 203, 1, 2, 0, 0, "Iron Shield of the Magic"),
        new(12, 204, 1, 0, 0, 0, "Hero Elixir"),
        new(12, 205, 1, 3, 0, 0, "Brave Hero Elixir"),
        new(12, 206, 1, 0, 0, 0, "Gladiator's Dagger"),
        new(12, 207, 1, 1, 0, 0, "Merciless Gladiator's Dagger"),
        new(12, 208, 2, 4, 3, 0, "Kundun's Madness Blade"),
        new(12, 209, 2, 5, 3, 0, "Kundun's Magic Spell Scroll"),
        new(12, 210, 2, 4, 6, 0, "Empire Guardians' Stronghold"),
        new(12, 211, 2, 5, 6, 0, "Ancient Icarus Scroll"),
        new(12, 212, 3, 7, 3, 0, "Arca's Prophecy"),
        new(12, 213, 3, 7, 4, 0, "Antonia's Sword"),
        new(12, 214, 3, 7, 5, 0, "Kundun's Seal Scroll"),
    ];

    /// <summary>Gets all 60 Season 9 Errtel rank option definitions with exact level curves (0..10).</summary>
    public static IReadOnlyList<ErrtelOptionSpec> ErrtelOptions { get; } =
    [
        new(0, 12, 221, 1, 1, 10000, 30, 65, 168, "Elemental Dmg +%d", [30, 33, 38, 45, 54, 65, 78, 93, 113, 138, 168], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(10, 12, 221, 2, 1, 2000, 5, 10, 20, "+%d%% Attack Against Fire Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(11, 12, 221, 2, 2, 2000, 5, 10, 20, "+%d%% Attack Against Water Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(12, 12, 221, 2, 3, 2000, 5, 10, 20, "+%d%% Attack Against Earth Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(13, 12, 221, 2, 4, 2000, 5, 10, 20, "+%d%% Attack Against Wind Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(14, 12, 221, 2, 5, 2000, 5, 10, 20, "+%d%% Attack Against Dark Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(20, 12, 221, 3, 1, 5000, 30, 80, 207, "Elemental Attack Dmg (in PvP) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(21, 12, 221, 3, 2, 5000, 30, 80, 207, "Elemental Attack Dmg (in Raids) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(30, 12, 221, 4, 1, 5000, 30, 80, 207, "Ranged Elemental Attack Dmg (in PvP) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(31, 12, 221, 4, 2, 5000, 30, 80, 207, "Melee Elemental Attack Dmg (in PvP) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(40, 12, 221, 5, 1, 5000, 5, 10, 20, "Elemental Critical Rate (in PvP) +%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(41, 12, 221, 5, 2, 5000, 5, 10, 20, "Elemental Critical Rate (in Raids) +%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(50, 12, 231, 1, 1, 10000, 10, 35, 85, "Elemental Defense +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(60, 12, 231, 2, 1, 2000, 5, 10, 20, "+%d%% Defense Against Fire Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(61, 12, 231, 2, 2, 2000, 5, 10, 20, "+%d%% Defense Against Water Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(62, 12, 231, 2, 3, 2000, 5, 10, 20, "+%d%% Defense Against Earth Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(63, 12, 231, 2, 4, 2000, 5, 10, 20, "+%d%% Defense Against Wind Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(64, 12, 231, 2, 5, 2000, 5, 10, 20, "+%d%% Defense Against Dark Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(70, 12, 231, 3, 1, 5000, 10, 35, 85, "Elemental Defense (in PvP) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(71, 12, 231, 3, 2, 5000, 10, 35, 85, "Elemental Defense (in Raids) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(80, 12, 231, 4, 1, 5000, 10, 35, 85, "Ranged Elemental Defense (in PvP) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(81, 12, 231, 4, 2, 5000, 10, 35, 85, "Melee Elemental Defense (in PvP) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(90, 12, 231, 5, 1, 5000, 5, 10, 20, "Elemental Dmg (in PvP) -%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(91, 12, 231, 5, 2, 5000, 5, 10, 20, "Elemental Dmg (in Raids) -%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 5000]),
        new(100, 12, 241, 1, 1, 10000, 5, 10, 20, "Elemental Attack Success Rate +%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(110, 12, 241, 2, 1, 2000, 5, 10, 20, "+%d%% Attack Against Fire Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(111, 12, 241, 2, 2, 2000, 5, 10, 20, "+%d%% Attack Against Water Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(112, 12, 241, 2, 3, 2000, 5, 10, 20, "+%d%% Attack Against Earth Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(113, 12, 241, 2, 4, 2000, 5, 10, 20, "+%d%% Attack Against Wind Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(114, 12, 241, 2, 5, 2000, 5, 10, 20, "+%d%% Attack Against Dark Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(120, 12, 241, 3, 1, 5000, 30, 80, 207, "Elemental Attack Dmg (in PvP) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(121, 12, 241, 3, 2, 5000, 30, 80, 207, "Elemental Attack Dmg (in Raids) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(130, 12, 241, 4, 1, 5000, 30, 80, 207, "Ranged Elemental Attack Dmg (in PvP) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(131, 12, 241, 4, 2, 5000, 30, 80, 207, "Melee Elemental Attack Dmg (in PvP) +%d", [30, 35, 43, 54, 66, 80, 97, 117, 142, 172, 207], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(140, 12, 241, 5, 1, 5000, 5, 15, 30, "Elemental Damage (in PvP) +%d%%", [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(141, 12, 241, 5, 2, 5000, 5, 15, 30, "Elemental Damage (in Raids) +%d%%", [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(150, 12, 251, 1, 1, 10000, 5, 10, 20, "Elemental Defense Success Rate +%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(160, 12, 251, 2, 1, 2000, 5, 10, 20, "+%d%% Defense Against Fire Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(161, 12, 251, 2, 2, 2000, 5, 10, 20, "+%d%% Defense Against Water Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(162, 12, 251, 2, 3, 2000, 5, 10, 20, "+%d%% Defense Against Earth Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(163, 12, 251, 2, 4, 2000, 5, 10, 20, "+%d%% Defense Against Wind Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(164, 12, 251, 2, 5, 2000, 5, 10, 20, "+%d%% Defense Against Dark Element", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(170, 12, 251, 3, 1, 5000, 10, 35, 85, "Elemental Defense (in PvP) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 4000]),
        new(171, 12, 251, 3, 2, 5000, 10, 35, 85, "Elemental Defense (in Raids) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 4000]),
        new(180, 12, 251, 4, 1, 5000, 10, 35, 85, "Ranged Elemental Defense (in PvP) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 4000]),
        new(181, 12, 251, 4, 2, 5000, 10, 35, 85, "Melee Elemental Defense (in PvP) +%d", [10, 13, 17, 22, 28, 35, 43, 52, 62, 73, 85], [0, 9000, 8000, 7000, 7000, 6000, 6000, 6000, 5000, 5000, 4000]),
        new(190, 12, 251, 5, 1, 5000, 5, 15, 30, "Elemental Damage Absorb (in PvP) %d%%", [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(191, 12, 251, 5, 2, 5000, 5, 15, 30, "Elemental Damage Absorb (in Raids) %d%%", [5, 7, 9, 11, 13, 15, 18, 21, 24, 27, 30], [0, 8000, 8000, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000]),
        new(200, 12, 261, 1, 1, 10000, 1, 6, 15, "Elemental Debuff Success Rate +%d%%", [1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 15], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(210, 12, 261, 2, 1, 2500, 10, 35, 60, "Strength +%d", [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(211, 12, 261, 2, 2, 2500, 10, 35, 60, "Agility +%d", [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(212, 12, 261, 2, 3, 2500, 10, 35, 60, "Energy +%d", [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(213, 12, 261, 2, 4, 2500, 10, 35, 60, "Stamina +%d", [10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(220, 12, 261, 3, 1, 2500, 20, 50, 100, "Maximum HP +%d", [20, 25, 30, 35, 40, 50, 60, 70, 80, 90, 100], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(221, 12, 261, 3, 2, 2500, 20, 50, 100, "Maximum Mana +%d", [20, 25, 30, 35, 40, 50, 60, 70, 80, 90, 100], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(222, 12, 261, 3, 3, 2500, 20, 50, 100, "Maximum AG +%d", [20, 25, 30, 35, 40, 50, 60, 70, 80, 90, 100], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(223, 12, 261, 3, 4, 2500, 500, 750, 1000, "Maximum SP +%d", [500, 550, 600, 650, 700, 750, 800, 850, 900, 950, 1000], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(230, 12, 261, 4, 1, 5000, 5, 10, 20, "Elemental Attack Excellent Rate (in PvP) +%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(231, 12, 261, 4, 2, 5000, 5, 10, 20, "Elemental Attack Excellent Rate (in Raids) +%d%%", [5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
        new(240, 12, 261, 5, 1, 10000, 1, 6, 15, "Additional Elemental Occurence Chance +%d%%", [1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 15], [0, 7000, 7000, 6000, 6000, 5000, 5000, 4000, 4000, 3000, 3000]),
    ];

    /// <summary>Gets all 55 Errtel extraction success rates by rank &amp; level.</summary>
    public static IReadOnlyList<ErrtelExtractRateSpec> ErrtelExtractionRates { get; } =
    [
        new(0, 1, 0, 10000),
        new(1, 1, 1, 10000),
        new(2, 1, 2, 10000),
        new(3, 1, 3, 9500),
        new(4, 1, 4, 9500),
        new(5, 1, 5, 9500),
        new(6, 1, 6, 9000),
        new(7, 1, 7, 9000),
        new(8, 1, 8, 9000),
        new(9, 1, 9, 8500),
        new(10, 1, 10, 8500),
        new(11, 2, 0, 9000),
        new(12, 2, 1, 9000),
        new(13, 2, 2, 9000),
        new(14, 2, 3, 9000),
        new(15, 2, 4, 8500),
        new(16, 2, 5, 8500),
        new(17, 2, 6, 8500),
        new(18, 2, 7, 8000),
        new(19, 2, 8, 8000),
        new(20, 2, 9, 7500),
        new(21, 2, 10, 7500),
        new(22, 3, 0, 8000),
        new(23, 3, 1, 8000),
        new(24, 3, 2, 8000),
        new(25, 3, 3, 8000),
        new(26, 3, 4, 7500),
        new(27, 3, 5, 7500),
        new(28, 3, 6, 7500),
        new(29, 3, 7, 7000),
        new(30, 3, 8, 7000),
        new(31, 3, 9, 7000),
        new(32, 3, 10, 7000),
        new(33, 4, 0, 8000),
        new(34, 4, 1, 8000),
        new(35, 4, 2, 8000),
        new(36, 4, 3, 8000),
        new(37, 4, 4, 7500),
        new(38, 4, 5, 7500),
        new(39, 4, 6, 7500),
        new(40, 4, 7, 7000),
        new(41, 4, 8, 7000),
        new(42, 4, 9, 7000),
        new(43, 4, 10, 7000),
        new(44, 5, 0, 8000),
        new(45, 5, 1, 8000),
        new(46, 5, 2, 8000),
        new(47, 5, 3, 8000),
        new(48, 5, 4, 7500),
        new(49, 5, 5, 7500),
        new(50, 5, 6, 7500),
        new(51, 5, 7, 7000),
        new(52, 5, 8, 7000),
        new(53, 5, 9, 7000),
        new(54, 5, 10, 7000),
    ];

    /// <summary>Gets all 30 Pentagram and Errtel mix recipes.</summary>
    public static IReadOnlyList<PentagramMixSpec> PentagramMixes { get; } =
    [
        new(0, 1, 8000, 100000, 0, 0, 0, "12:148(Mithril Fragment Bunch)x1 + 12:15(Jewel of Chaos)x1"),
        new(0, 2, 6000, 100000, 0, 0, 0, "12:149(Elixir Fragment Bunch)x1 + 12:15(Jewel of Chaos)x1"),
        new(0, 3, 5000, 100000, 0, 0, 0, "12:145(Mithril)x1 + 12:147(Elixir)x1 + 14:13(Jewel of Bless)x1"),
        new(0, 4, 5000, 100000, 0, 0, 0, "12:200(Muren's Book of Magic)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 5, 5000, 100000, 0, 0, 0, "12:201(Scroll of Etramu)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 6, 5000, 100000, 0, 0, 0, "12:202(Lorencia Knights' Iron Shield)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 7, 5000, 100000, 0, 0, 0, "12:203(Iron Shield of the Magic)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 8, 5000, 100000, 0, 0, 0, "12:204(Hero Elixir)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 9, 5000, 100000, 0, 0, 0, "12:205(Brave Hero Elixir)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 10, 5000, 100000, 0, 0, 0, "12:206(Gladiator's Dagger)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 11, 5000, 100000, 0, 0, 0, "12:207(Merciless Gladiator's Dagger)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 12, 5000, 100000, 0, 0, 0, "12:208(Kundun's Madness Blade)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 13, 5000, 100000, 0, 0, 0, "12:209(Kundun's Magic Spell Scroll)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 14, 5000, 100000, 0, 0, 0, "12:210(Empire Guardians' Stronghold)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 15, 5000, 100000, 0, 0, 0, "12:211(Ancient Icarus Scroll)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 16, 5000, 100000, 0, 0, 0, "12:212(Arca's Prophecy)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 17, 5000, 100000, 0, 0, 0, "12:213(Antonia's Sword)x1 + 14:42(Jewel of Harmony)x1"),
        new(0, 18, 5000, 100000, 0, 0, 0, "12:214(Kundun's Seal Scroll)x1 + 14:42(Jewel of Harmony)x1"),
        new(2, 1, 0, 100000, 0, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 2, 0, 100000, 1, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 3, 0, 150000, 2, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 4, 0, 200000, 3, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 5, 0, 250000, 4, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 6, 0, 300000, 5, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 7, 0, 350000, 6, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 8, 0, 400000, 7, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 9, 0, 450000, 8, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(2, 10, 0, 500000, 9, 0, 1, "12:150(Jewel Combination Frame)x1 + 14:13(Jewel of Bless)x1"),
        new(3, 2, 5000, 100000, 0, 1, 1, "12:151(Spirit Powder)x1 + 14:13(Jewel of Bless)x1 + 14:14(Jewel of Soul)x1 + Rank1..5Errtel(num=1)x1"),
        new(3, 3, 5000, 100000, 0, 2, 1, "12:151(Spirit Powder)x2 + 14:13(Jewel of Bless)x2 + 14:14(Jewel of Soul)x2 + Rank1..5Errtel(num=1)x1"),
    ];

    /// <summary>Gets all 7 Pentagram combo option definitions.</summary>
    public static IReadOnlyList<PentagramComboOptionSpec> PentagramComboOptions { get; } =
    [
        new(1, "Pentagram damage +10%%", [new(221, 2, 3)]),
        new(2, "Pentagram defense +10%%", [new(221, 2, 3)]),
        new(3, "Elemental critical damage chance +10%%", [new(221, 2, 3)]),
        new(4, "Defense to elemental defense +5%%", [new(221, 3, 5), new(231, 3, 5)]),
        new(5, "Damage to elemental attack +1%%", [new(221, 3, 5), new(231, 3, 5)]),
        new(6, "Resistance against stronger element +5%%", [new(231, 3, 6), new(241, 3, 6)]),
        new(7, "Resistance against elemental attack +5%%", [new(231, 3, 6), new(241, 3, 6), new(251, 3, 6)]),
    ];

    /// <summary>Gets the 47 Season 9 monsters that have elemental attributes.</summary>
    public static IReadOnlyList<PentagramMonsterElement> MonsterElements { get; } =
    [
        MonsterElement(586, PentagramElement.Random, 318, 342, 587, 195, 216), // Devilfairy
        MonsterElement(587, PentagramElement.Random, 345, 368, 550, 185, 245), // Elemental Beast
        MonsterElement(588, PentagramElement.Random, 365, 389, 590, 220, 277), // Elemental Knight
        MonsterElement(589, PentagramElement.Random, 385, 417, 750, 235, 306), // Ubaid Devilfairy
        MonsterElement(590, PentagramElement.Random, 422, 446, 830, 240, 336), // Ubaid Elemental Beast
        MonsterElement(591, PentagramElement.Random, 456, 481, 860, 255, 351), // Ubaid Elemental Knight
        MonsterElement(592, PentagramElement.Water, 472, 499, 950, 315, 240), // Undine
        MonsterElement(593, PentagramElement.Fire, 463, 486, 950, 315, 255), // Salamander
        MonsterElement(594, PentagramElement.Wind, 495, 512, 950, 315, 275), // Sylphid
        MonsterElement(595, PentagramElement.Earth, 458, 485, 950, 315, 225), // Gnome
        MonsterElement(596, PentagramElement.Darkness, 467, 483, 950, 315, 235), // Hellraiser
        MonsterElement(608, PentagramElement.Random, 486, 511, 890, 270, 371), // Debenter Devilfairy
        MonsterElement(609, PentagramElement.Random, 516, 541, 920, 285, 391), // Deventer Elemental Beast
        MonsterElement(610, PentagramElement.Random, 546, 571, 950, 300, 411), // Debenter Elemental Knight
        MonsterElement(611, PentagramElement.Fire, 495, 523, 997, 330, 252), // Sellihoden
        MonsterElement(612, PentagramElement.Water, 486, 510, 997, 330, 267), // Ukanva
        MonsterElement(613, PentagramElement.Wind, 519, 537, 997, 330, 288), // Silla
        MonsterElement(614, PentagramElement.Earth, 480, 509, 997, 330, 236), // Normus
        MonsterElement(615, PentagramElement.Darkness, 490, 507, 997, 330, 246), // Muff
        MonsterElement(627, PentagramElement.Fire, 0, 0, 0, 0, 200), // Cursed Fire Tower
        MonsterElement(628, PentagramElement.Water, 0, 0, 0, 0, 200), // Cursed Water Tower
        MonsterElement(629, PentagramElement.Earth, 0, 0, 0, 0, 200), // Cursed Earth Tower
        MonsterElement(630, PentagramElement.Wind, 0, 0, 0, 0, 200), // Cursed Wind Tower
        MonsterElement(631, PentagramElement.Darkness, 0, 0, 0, 0, 200), // Cursed Darkness Tower
        MonsterElement(632, PentagramElement.Water, 594, 627, 1196, 396, 302), // Cursed Undine
        MonsterElement(633, PentagramElement.Fire, 583, 612, 1196, 396, 320), // Cursed Salamander
        MonsterElement(634, PentagramElement.Wind, 622, 644, 1196, 396, 345), // Cursed Sylphid
        MonsterElement(635, PentagramElement.Earth, 576, 610, 1196, 396, 283), // Cursed Gnome
        MonsterElement(636, PentagramElement.Darkness, 588, 608, 1196, 396, 295), // Cursed Hellraiser
        MonsterElement(637, PentagramElement.Fire, 712, 752, 1435, 475, 362), // Cursed Sellihoden
        MonsterElement(638, PentagramElement.Water, 699, 734, 1435, 475, 384), // Cursed Ukanva
        MonsterElement(639, PentagramElement.Wind, 746, 772, 1435, 475, 414), // Cursed Silla
        MonsterElement(640, PentagramElement.Earth, 691, 732, 1435, 475, 339), // Cursed Normus
        MonsterElement(641, PentagramElement.Darkness, 705, 729, 1435, 475, 354), // Cursed Muff
        MonsterElement(652, PentagramElement.Random, 100, 200, 500, 300, 100), // Golden Goblin
        MonsterElement(653, PentagramElement.Random, 200, 500, 1000, 500, 300), // Golden Titan
        MonsterElement(654, PentagramElement.Random, 400, 600, 1500, 700, 700), // Golden Tantalos
        MonsterElement(655, PentagramElement.Random, 500, 650, 1500, 800, 700), // Golden Erohim
        MonsterElement(656, PentagramElement.Random, 550, 750, 1500, 1000, 800), // Golden Hell Maine
        MonsterElement(657, PentagramElement.Random, 650, 850, 1600, 1200, 1000), // Golden Kundun
        MonsterElement(670, PentagramElement.Random, 318, 342, 587, 195, 216), // Uruk Devil Fairy
        MonsterElement(671, PentagramElement.Random, 318, 342, 587, 195, 216), // Uruk Elemental Beast
        MonsterElement(672, PentagramElement.Random, 318, 342, 587, 195, 216), // Uruk Elemental Knight
        MonsterElement(673, PentagramElement.Random, 318, 342, 587, 195, 216), // Lord Silvester
        MonsterElement(678, PentagramElement.Random, 318, 342, 587, 195, 216), // Lord Devil Fairy
        MonsterElement(679, PentagramElement.Random, 318, 342, 587, 195, 216), // Lord Elemental Beast
        MonsterElement(680, PentagramElement.Random, 318, 342, 587, 195, 216), // Lord Elemental Knight
    ];

    private static PentagramMonsterElement MonsterElement(
        int monsterNumber,
        PentagramElement element,
        int damageMin,
        int damageMax,
        int attackRate,
        int defenseRate,
        int defense) => new()
        {
            MonsterNumber = monsterNumber,
            Element = element,
            DamageMin = damageMin,
            DamageMax = damageMax,
            AttackRate = attackRate,
            DefenseRate = defenseRate,
            Defense = defense,
        };
}
