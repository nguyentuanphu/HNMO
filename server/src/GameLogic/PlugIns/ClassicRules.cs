// <copyright file="ClassicRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Interfaces;
using HNMO.Persistence;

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
    /// Skills of later seasons, which are off on Classic: castle siege, Infinity Arrow, Fenrir, Illusion Temple, Season 4,
    /// Dark Lord, Summoner, Rage Fighter, master skills, Season 9 and HNMO's own skills 700 to 727.
    /// Every other skill works, so the original ones, the ones of 0.97p (Decay, Ice Storm, Nova) and the ones which a host adds.
    /// A test compares this list with the skills which are shipped, so a new shipped skill has to be decided.
    /// </summary>
    public static IReadOnlySet<short> LaterSkillNumbers { get; } = new HashSet<short>(
    [
        .. Expand("44-46, 57"), // Castle siege
        .. Expand("60-74, 76-79"), // Dark Lord, castle siege, Plasma Storm and Infinity Arrow
        .. Expand("200-204, 210-215, 217-219, 221-225, 230, 232-239"), // Monsters, Illusion Temple, Summoner and Season 4
        .. Expand("250-253, 260-270"), // Monsters and Rage Fighter
        .. Expand("300-322, 324-364, 366-372, 374, 375, 377-394, 397-407, 409-443, 446-463, 465-473, 476, 478-497, 505-524, " +
            "526-536, 538, 539, 548-552, 554, 555, 557-569, 571-573, 578-616"), // Master skills
        .. Expand("618-621"), // Season 9
        .. Expand("700-727"), // HNMO's own skills
    ]);

    /// <summary>
    /// Quests of later seasons by (Group, Number), which are off on Classic: the ones of Devin and of the Elf Soldier.
    /// Every other quest works, so the ones of Sevina, the ones of Marlon (0.97p) and the ones which a host adds.
    /// A test compares this list with the quests which are shipped, so a new shipped quest has to be decided.
    /// </summary>
    public static IReadOnlySet<(short Group, short Number)> LaterQuests { get; } = new HashSet<(short Group, short Number)>(
    [
        .. Expand("4-6").Select(number => ((short)0, number)), // Devin: the quests of the third class
        .. Expand("4, 9, 15, 20, 23-25, 29, 31, 33-35, 40, 41, 49, 54, 62, 67, 69, 71, 74, 77, 80, 83, 90").Select(number => ((short)1, number)), // Elf Soldier: Episode 1
        .. Expand("8, 11, 26, 29, 39, 48, 57, 66, 75").Select(number => ((short)2, number)), // Elf Soldier: Episode 2
        .. Expand("3, 4, 6-9, 12-15, 18-21, 24-27, 30-33, 36-39, 42-45, 48-51, 54-57, 60-63, 66-69, 72-75, 78-81, 84-87, 90-93, " +
            "96-99").Select(number => ((short)15, number)), // Elf Soldier
        .. Expand("1, 4-7, 10-13, 16, 17, 20, 21, 24, 25, 28, 29, 32, 33, 36, 37, 40, 41, 44, 45, 48, 49, 52, 53, 56, 57, 60, 61, " +
            "64, 65, 68, 69, 72, 73, 76, 77, 80, 81, 84, 85, 88, 89, 92, 93, 96, 99, 102, 105, 108, 111, 114, 117, 120, " +
            "123, 126, 129").Select(number => ((short)18, number)), // Elf Soldier
        .. Expand("5-44, 50-89, 95-134").Select(number => ((short)19, number)), // Elf Soldier: Episode 19
        .. Expand("1").Select(number => ((short)40, number)), // Trials of HNMO's own skills
    ]);

    /// <summary>
    /// The monsters and NPCs which belong to Classic although they are not known as content of 0.97d.
    /// </summary>
    public static IReadOnlySet<short> LaterMonstersOfClassic { get; } = new HashSet<short>
    {
        229, // Marlon with his quests of 0.97p

        // Their first version is not known. The owner chose to have them on.
        78, 80, 81, 82, 83, // Golden invasion: Golden Goblin, Lizard King, Vepar, Tantallos, Wheel
        230, 231, // Alex, Thompson the Merchant
    };

    /// <summary>
    /// The items which belong to Classic although they are not known as content of 0.97d.
    /// </summary>
    public static IReadOnlySet<(byte Group, short Number)> LaterItemsOfClassic { get; } = new HashSet<(byte Group, short Number)>
    {
        (4, 19), (15, 16), (15, 17), (15, 18), // 0.97p: Great Reign Crossbow, scrolls of Decay, Ice Storm and Nova

        // Their first version is not known. The owner chose to have them on.
        (13, 20), (13, 21), (13, 22), (13, 23), (13, 24), // Wizard's Ring, rings of Fire, Earth, Wind and Magic
        (13, 25), (13, 26), (13, 27), (13, 28), // Pendants of Ice, Wind, Water and Ability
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

    /// <summary>Gets whether players may learn and use skill <paramref name="skillNumber"/> in Classic 0.97d (or outside Classic).</summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsSkillAllowed(short skillNumber) => !Active || !LaterSkillNumbers.Contains(skillNumber);

    /// <summary>
    /// Gets whether <paramref name="quest"/> is allowed in Classic 0.97d (or outside Classic).
    /// A quest which the host created is allowed, also when it has the group and number of a later quest.
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsQuestAllowed(QuestDefinition quest) =>
        !Active
        || ((quest.QualifiedCharacter is not { } characterClass || IsClassAllowed(characterClass.Number))
            && (!LaterQuests.Contains((quest.Group, quest.Number)) || IsCreatedByHost(quest)));

    /// <summary>Gets whether the monster or NPC belongs to Classic 0.97d.</summary>
    /// <param name="monster">The monster or NPC.</param>
    /// <returns><c>true</c> if it belongs to Classic.</returns>
    public static bool BelongsToClassic(MonsterDefinition monster) =>
        monster.IntroducedIn is not GameVersion.Unknown and <= GameVersion.Version097d || LaterMonstersOfClassic.Contains(monster.Number);

    /// <summary>Gets whether the item belongs to Classic 0.97d.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it belongs to Classic.</returns>
    public static bool BelongsToClassic(ItemDefinition item) =>
        item.IntroducedIn is not GameVersion.Unknown and <= GameVersion.Version097d || LaterItemsOfClassic.Contains((item.Group, item.Number));

    /// <summary>Gets whether mini-game <paramref name="type"/> level <paramref name="gameLevel"/> is allowed in Classic 0.97d (or outside Classic).</summary>
    /// <param name="type">The mini-game type.</param>
    /// <param name="gameLevel">The mini-game level.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsMiniGameAllowed(MiniGameType type, byte gameLevel) => !Active || type switch
    {
        MiniGameType.BloodCastle => gameLevel is >= 1 and <= 6,
        MiniGameType.DevilSquare => gameLevel is >= 1 and <= 4,
        _ => false,
    };

    /// <summary>
    /// The shipped quests have an identifier which is made of their type (0x700), group, number and class; new ones get a random one.
    /// </summary>
    private static bool IsCreatedByHost(QuestDefinition quest) =>
        quest.GetId() is var id && id != Guid.Empty && !id.ToString().StartsWith("00000700-", StringComparison.Ordinal);

    /// <summary>Gets the numbers of a list like <c>44-46, 57</c>.</summary>
    private static IEnumerable<short> Expand(string ranges)
    {
        foreach (var range in ranges.Split(',', StringSplitOptions.TrimEntries))
        {
            var ends = range.Split('-');
            for (var number = short.Parse(ends[0], CultureInfo.InvariantCulture); number <= short.Parse(ends[^1], CultureInfo.InvariantCulture); number++)
            {
                yield return number;
            }
        }
    }
}
