// <copyright file="ClassicRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>
/// Server-side Classic 0.97d realm rules enforced when running the <c>classic</c> instance
/// (<see cref="HnmoSeasonInstance.IsClassic"/>): restricts classes to DK/DW/Elf/MG (and their 2nd evolutions),
/// limits events to Blood Castle 1-6 and Devil Square 1-4, restricts maps to 0.97d worlds (maps 0..16),
/// disables post-0.97d progression caps, and switches off the skills and quests of later seasons.
/// </summary>
/// <remarks>
/// The rules are checked when something is used, not written into the database: a character which already has a
/// later skill or quest keeps it stored, it just can't use it on Classic.
/// </remarks>
public static class ClassicRules
{
    /// <summary>Classic 0.97d maximum character level.</summary>
    public const short MaximumLevel = 350;

    /// <summary>Classic 0.97d maximum master level (none).</summary>
    public const short MaximumMasterLevel = 0;

    /// <summary>The highest Blood Castle of Classic 0.97d.</summary>
    public const byte HighestBloodCastle = 6;

    /// <summary>The highest Devil Square of Classic 0.97d.</summary>
    public const byte HighestDevilSquare = 4;

    /// <summary>Classic 0.97d allowed character class numbers: DW (0/2), DK (4/6), Elf (8/10), MG (12).</summary>
    public static IReadOnlySet<byte> AllowedCharacterClassNumbers { get; } = new HashSet<byte>
    {
        0, 2, // Dark Wizard, Soul Master
        4, 6, // Dark Knight, Blade Knight
        8, 10, // Fairy Elf, Muse Elf
        12, // Magic Gladiator
    };

    /// <summary>Classic 0.97d allowed maps by (Number, Discriminator).</summary>
    public static IReadOnlySet<(short Number, int Discriminator)> AllowedMaps { get; } = new HashSet<(short Number, int Discriminator)>
    {
        (0, 0), // Lorencia
        (1, 0), // Dungeon
        (2, 0), // Devias
        (3, 0), // Noria
        (4, 0), // Lost Tower
        (5, 0), // Exile
        (6, 0), // Arena
        (7, 0), // Atlans
        (8, 0), // Tarkan
        (9, 1), // Devil Square 1
        (9, 2), // Devil Square 2
        (9, 3), // Devil Square 3
        (9, 4), // Devil Square 4
        (10, 0), // Icarus
        (11, 0), // Blood Castle 1
        (12, 0), // Blood Castle 2
        (13, 0), // Blood Castle 3
        (14, 0), // Blood Castle 4
        (15, 0), // Blood Castle 5
        (16, 0), // Blood Castle 6
    };

    /// <summary>
    /// Classic 0.97d allowed skill numbers: the original skills of DK/DW/Elf/MG, 0.95k and 0.96y.
    /// Skills of 0.97p (Decay, Ice Storm, Nova), the seasons, master skills and HNMO's own skills are off.
    /// </summary>
    public static IReadOnlySet<short> AllowedSkillNumbers { get; } = new HashSet<short>
    {
        1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 17, // Dark Wizard: Poison .. Inferno, Energy Ball
        15, 16, // 0.95k: Teleport Ally, Soul Barrier
        18, 19, 20, 21, 22, 23, // Skills of shields and melee weapons: Defense, Falling Slash, Lunge, Uppercut, Cyclone, Slash
        24, 26, 27, 28, // Fairy Elf: Triple Shot, Heal, Greater Defense, Greater Damage
        30, 31, 32, 33, 34, 35, 36, // Summons of the Fairy Elf: Goblin .. Soldier
        41, 42, 43, 47, 48, // Dark Knight: Twisting Slash, Rageful Blow, Death Stab, Impale, Swell Life
        49, // Fire Breath of the Dinorant
        51, 52, // Fairy Elf: Ice Arrow, Penetration
        55, // Magic Gladiator: Fire Slash
        56, // Power Slash: its first version is not known, but the 0.96y Rune Blade has it, so it stays on.
    };

    /// <summary>
    /// Classic 0.97d allowed quests by (Group, Number): the two class quests of Sevina.
    /// The quests of Marlon came with 0.97p, all others with the seasons.
    /// </summary>
    public static IReadOnlySet<(short Group, short Number)> AllowedQuests { get; } = new HashSet<(short Group, short Number)>
    {
        (0, 0), // Find the 'Scroll of Emperor'
        (0, 1), // Treasures of MU
    };

    /// <summary>Gets or sets a test override for <see cref="Active"/> (<c>null</c> = read <see cref="HnmoSeasonInstance.IsClassic"/>).</summary>
    internal static bool? ActiveOverride { get; set; }

    /// <summary>Gets a value indicating whether Classic 0.97d rules apply on this server process.</summary>
    public static bool Active => ActiveOverride ?? HnmoSeasonInstance.IsClassic;

    /// <summary>Gets whether character class <paramref name="classNumber"/> is allowed in Classic 0.97d (or outside Classic).</summary>
    /// <param name="classNumber">The character class number.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsClassAllowed(byte classNumber) => !Active || AllowedCharacterClassNumbers.Contains(classNumber);

    /// <summary>Gets whether map (<paramref name="mapNumber"/>, <paramref name="discriminator"/>) is allowed in Classic 0.97d (or outside Classic).</summary>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="discriminator">The map discriminator.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsMapAllowed(short mapNumber, int discriminator = 0) =>
        !Active || AllowedMaps.Contains((mapNumber, discriminator));

    /// <summary>Gets a value indicating whether the skill combo of the Blade Knight may be used; it came with 0.97p.</summary>
    public static bool IsSkillComboAllowed =>
        !Active || Classic.ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicAllowPost097dSkillsAndCombo);

    /// <summary>Gets whether players may learn and use skill <paramref name="skillNumber"/> in Classic 0.97d (or outside Classic).</summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsSkillAllowed(short skillNumber) =>
        !Active || Classic.ClassicQuirksEvaluator.IsClassicSkillAllowed(
            skillNumber,
            Classic.ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicAllowPost097dSkillsAndCombo));

    /// <summary>Gets whether quest (<paramref name="group"/>, <paramref name="number"/>) is allowed in Classic 0.97d (or outside Classic).</summary>
    /// <param name="group">The quest group.</param>
    /// <param name="number">The quest number.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsQuestAllowed(short group, short number) => !Active || AllowedQuests.Contains((group, number));

    /// <summary>Gets whether mini-game <paramref name="type"/> level <paramref name="gameLevel"/> is allowed in Classic 0.97d (or outside Classic).</summary>
    /// <param name="type">The mini-game type.</param>
    /// <param name="gameLevel">The mini-game level.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsMiniGameAllowed(MiniGameType type, byte gameLevel) => !Active || type switch
    {
        MiniGameType.BloodCastle => gameLevel is >= 1 and <= HighestBloodCastle,
        MiniGameType.DevilSquare => gameLevel is >= 1 and <= HighestDevilSquare,
        _ => false,
    };
}
