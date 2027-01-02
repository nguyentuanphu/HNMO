// <copyright file="StarterKitWeapons.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Onboarding;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;

/// <summary>
/// Why a weapon of the starter kit can't be used by a new character of a class.
/// </summary>
public enum StarterWeaponProblem
{
    /// <summary>The weapon can be equipped.</summary>
    None,

    /// <summary>The game data has no item with this group and number.</summary>
    UnknownItem,

    /// <summary>The item isn't active in the game data.</summary>
    Inactive,

    /// <summary>The item isn't a weapon (not of the weapon groups 0-5, or ammunition).</summary>
    NotAWeapon,

    /// <summary>The item can't be put into a hand slot.</summary>
    WrongSlot,

    /// <summary>The class may not wear the item.</summary>
    WrongClass,

    /// <summary>The item can't have this item level.</summary>
    ItemLevel,

    /// <summary>The item can't have luck.</summary>
    NoLuck,

    /// <summary>The item can't have the other options (skill, additional option, excellent options).</summary>
    InvalidOptions,

    /// <summary>A new character's level is below the item's level requirement.</summary>
    CharacterLevel,

    /// <summary>A new character's stats are below the item's stat requirements.</summary>
    Stats,
}

/// <summary>
/// A weapon row of the starter kit which a new character of its class can't use.
/// </summary>
/// <param name="ClassNumber">The class.</param>
/// <param name="Row">The row, as the admin made it; it's not changed.</param>
/// <param name="Problem">Why it can't be used.</param>
public sealed record StarterWeaponConflict(int ClassNumber, StarterKitItem Row, StarterWeaponProblem Problem);

/// <summary>
/// A weapon row marked <see cref="StarterKitItem.StatsFirst"/> which a new character of its class can equip after it
/// spent stat points: an approved exception, reported as information.
/// </summary>
/// <param name="ClassNumber">The class.</param>
/// <param name="Row">The row.</param>
/// <param name="Missing">The stats which a new character lacks, each with how many points are missing.</param>
public sealed record StarterWeaponStatsFirst(int ClassNumber, StarterKitItem Row, IReadOnlyList<(string Stat, int Missing)> Missing);

/// <summary>
/// What <see cref="StarterKitWeapons.AddForAllClasses"/> did per class.
/// </summary>
public sealed class StarterWeaponPlan
{
    /// <summary>Gets the rows which were added, one per class.</summary>
    public List<StarterKitItem> Added { get; } = new();

    /// <summary>
    /// Gets the classes which already had a weapon a new character can use, or one of the approved exceptions in
    /// <see cref="StatsFirst"/>.
    /// </summary>
    public List<int> AlreadyValid { get; } = new();

    /// <summary>Gets the weapon rows which a new character can equip after it spent stat points (approved exceptions).</summary>
    public List<StarterWeaponStatsFirst> StatsFirst { get; } = new();

    /// <summary>Gets the weapon rows a new character of their class can't use; nothing was added for those classes.</summary>
    public List<StarterWeaponConflict> Conflicts { get; } = new();

    /// <summary>Gets the classes for which the game data has no weapon a new character can use.</summary>
    public List<int> Unresolved { get; } = new();
}

/// <summary>
/// The weapons of the starter kit, checked by the equip rules of the game for a character which was just created: the
/// item's slot, its class, its options (<see cref="GameMasterItemFactory.IsValid"/>, as the kit is given), and its
/// level and stat requirements at the given item level (<see cref="PlayerItemExtensions.UnmetRequirements"/> on the
/// attributes of a new character, built like <see cref="CharacterInitialization.InitializeNewCharacter"/>).
/// </summary>
public static class StarterKitWeapons
{
    /// <summary>The item level of a weapon which <see cref="AddForAllClasses"/> adds.</summary>
    public const byte StarterItemLevel = 3;

    private const byte LastWeaponGroup = 5;

    /// <summary>
    /// Determines whether a row of the kit is a weapon row: of the weapon groups 0-5 and not ammunition (arrows, bolts).
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="row">The row.</param>
    /// <returns><c>true</c>, if it's a weapon row.</returns>
    public static bool IsWeaponRow(GameConfiguration configuration, StarterKitItem row)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(row);
        return row.Group is >= 0 and <= LastWeaponGroup
               && Find(configuration, row.Group, row.Number) is not { IsAmmunition: true };
    }

    /// <summary>
    /// Checks whether a new character of the class can equip the weapon of a kit row as the kit gives it.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="characterClass">The class of the new character.</param>
    /// <param name="row">The row.</param>
    /// <returns>The first problem; <see cref="StarterWeaponProblem.None"/>, if it can be equipped.</returns>
    public static StarterWeaponProblem Check(GameConfiguration configuration, CharacterClass characterClass, StarterKitItem row)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(row);
        return Check(configuration, characterClass, Find(configuration, row.Group, row.Number), SpecificationOf(row));
    }

    /// <summary>
    /// Checks whether a new character of the class can equip the item as specified.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="characterClass">The class of the new character.</param>
    /// <param name="definition">The item definition; <c>null</c>, if there's none.</param>
    /// <param name="specification">The item level and options.</param>
    /// <returns>The first problem; <see cref="StarterWeaponProblem.None"/>, if it can be equipped.</returns>
    public static StarterWeaponProblem Check(GameConfiguration configuration, CharacterClass characterClass, ItemDefinition? definition, ItemSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(characterClass);
        ArgumentNullException.ThrowIfNull(specification);
        using var attributes = CreateNewCharacterAttributes(configuration, characterClass);
        return Check(configuration, characterClass, definition, specification, attributes);
    }

    /// <summary>
    /// Adds a weapon with luck for every class a new character can have, when the kit has no weapon row for it yet.
    /// The weapon is the first one of the game data (the fewest qualified classes, then the lowest drop level) which a
    /// new character of the class can equip, at the highest item level up to <paramref name="itemLevel"/> at which one
    /// can be equipped (the stat requirements grow with the item level). Existing rows are never changed: a class with a weapon row its new
    /// characters can't use is reported as a conflict and gets nothing; a class without a fitting weapon in the game
    /// data is reported as unresolved.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="kitItems">The items of the kit; added rows are appended.</param>
    /// <param name="itemLevel">The item level of the added weapons; <see cref="StarterItemLevel"/> on the admin panel.</param>
    /// <returns>What was done per class.</returns>
    public static StarterWeaponPlan AddForAllClasses(GameConfiguration configuration, IList<StarterKitItem> kitItems, byte itemLevel = StarterItemLevel)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(kitItems);

        var plan = new StarterWeaponPlan();
        var candidates = configuration.Items
            .Where(i => i.IsActive && i.Group <= LastWeaponGroup && !i.IsAmmunition)
            .OrderBy(i => i.QualifiedCharacters.Count)
            .ThenBy(i => i.DropLevel)
            .ThenBy(i => i.Group)
            .ThenBy(i => i.Number)
            .ToList();

        foreach (var characterClass in configuration.CharacterClasses.Where(c => c.CanGetCreated).OrderBy(c => c.Number))
        {
            using var attributes = CreateNewCharacterAttributes(configuration, characterClass);
            // A row with no pieces isn't handed out (OnboardingEngine.KitItemsOf), so it gives the class no weapon.
            var rows = kitItems
                .Where(row => row.Count > 0 && (row.ClassNumber == characterClass.Number || row.ClassNumber < 0) && IsWeaponRow(configuration, row))
                .ToList();
            if (rows.Count > 0)
            {
                var conflicts = new List<StarterWeaponConflict>();
                foreach (var row in rows)
                {
                    var definition = Find(configuration, row.Group, row.Number);
                    var problem = Check(configuration, characterClass, definition, SpecificationOf(row), attributes);
                    if (problem == StarterWeaponProblem.Stats && row.StatsFirst)
                    {
                        plan.StatsFirst.Add(new StarterWeaponStatsFirst(characterClass.Number, row, MissingStats(configuration, definition!, SpecificationOf(row), attributes)));
                    }
                    else if (problem != StarterWeaponProblem.None)
                    {
                        conflicts.Add(new StarterWeaponConflict(characterClass.Number, row, problem));
                    }
                }

                if (conflicts.Count > 0)
                {
                    plan.Conflicts.AddRange(conflicts);
                }
                else
                {
                    plan.AlreadyValid.Add(characterClass.Number);
                }

                continue;
            }

            // The stat requirements grow with the item level: on the real data a new character can't equip any +3 weapon,
            // so the highest item level up to itemLevel which it can equip is taken.
            ItemDefinition? weapon = null;
            var level = itemLevel;
            for (var tryLevel = (int)itemLevel; tryLevel >= 0 && weapon is null; tryLevel--)
            {
                level = (byte)tryLevel;
                weapon = candidates.FirstOrDefault(definition =>
                    Check(configuration, characterClass, definition, new ItemSpecification((byte)definition.Group, definition.Number, level, Luck: true), attributes) == StarterWeaponProblem.None);
            }

            if (weapon is null)
            {
                plan.Unresolved.Add(characterClass.Number);
                continue;
            }

            var added = new StarterKitItem
            {
                Group = (short)weapon.Group,
                Number = weapon.Number,
                Level = level,
                Luck = true,
                Count = 1,
                Durability = 0, // full, at the item level
                ClassNumber = (short)characterClass.Number,
            };
            kitItems.Add(added);
            plan.Added.Add(added);
        }

        return plan;
    }

    /// <summary>
    /// Gets the stats which a new character of the class lacks for the weapon of a kit row, each with how many points
    /// are missing; empty when it can equip it or the row isn't a weapon it could equip after spending stat points.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="characterClass">The class of the new character.</param>
    /// <param name="row">The row.</param>
    /// <returns>The missing stats.</returns>
    public static IReadOnlyList<(string Stat, int Missing)> MissingStats(GameConfiguration configuration, CharacterClass characterClass, StarterKitItem row)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(row);
        using var attributes = CreateNewCharacterAttributes(configuration, characterClass);
        var definition = Find(configuration, row.Group, row.Number);
        return definition is null || Check(configuration, characterClass, definition, SpecificationOf(row), attributes) != StarterWeaponProblem.Stats
            ? Array.Empty<(string, int)>()
            : MissingStats(configuration, definition, SpecificationOf(row), attributes);
    }

    private static IReadOnlyList<(string Stat, int Missing)> MissingStats(GameConfiguration configuration, ItemDefinition definition, ItemSpecification specification, ItemAwareAttributeSystem attributes)
    {
        var item = GameMasterItemFactory.CreateItem(definition, specification);
        return PlayerItemExtensions.UnmetRequirements(attributes, item, configuration)
            .Select(r => (StatName(r.Attr), r.Value - (int)attributes[r.Attr]))
            .ToList();
    }

    // "Total Strength" -> "Strength": the requirement is on the total, the player raises the base.
    private static string StatName(AttributeDefinition attribute)
    {
        var name = attribute.Designation ?? string.Empty;
        return name.StartsWith("Total ", StringComparison.Ordinal) ? name["Total ".Length..] : name;
    }

    private static ItemSpecification SpecificationOf(StarterKitItem row) =>
        new((byte)Math.Clamp((int)row.Group, 0, 255), row.Number, row.Level, row.Skill, row.Luck, row.OptionLevel, row.ExcellentOptions);

    private static ItemDefinition? Find(GameConfiguration configuration, short group, short number) =>
        configuration.Items.FirstOrDefault(d => d.Group == group && d.Number == number);

    private static StarterWeaponProblem Check(GameConfiguration configuration, CharacterClass characterClass, ItemDefinition? definition, ItemSpecification specification, ItemAwareAttributeSystem attributes)
    {
        if (definition is null)
        {
            return StarterWeaponProblem.UnknownItem;
        }

        if (!definition.IsActive)
        {
            return StarterWeaponProblem.Inactive;
        }

        if (definition.Group > LastWeaponGroup || definition.IsAmmunition)
        {
            return StarterWeaponProblem.NotAWeapon;
        }

        if (definition.ItemSlot is not { } slot
            || !(slot.ItemSlots.Contains(InventoryConstants.LeftHandSlot) || slot.ItemSlots.Contains(InventoryConstants.RightHandSlot)))
        {
            return StarterWeaponProblem.WrongSlot;
        }

        return CheckEquipment(configuration, characterClass, definition, specification, attributes);
    }

    /// <summary>
    /// Checks whether a character with these attributes can equip an item of any equipment slot as specified.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="characterClass">The class of the character.</param>
    /// <param name="definition">The item definition.</param>
    /// <param name="specification">The item level and options.</param>
    /// <param name="attributes">The attributes of the character, see <see cref="CreateNewCharacterAttributes"/>.</param>
    /// <returns>The first problem; <see cref="StarterWeaponProblem.None"/>, if it can be equipped.</returns>
    internal static StarterWeaponProblem CheckEquipment(GameConfiguration configuration, CharacterClass characterClass, ItemDefinition definition, ItemSpecification specification, ItemAwareAttributeSystem attributes)
    {
        if (!definition.QualifiedCharacters.Contains(characterClass))
        {
            return StarterWeaponProblem.WrongClass;
        }

        if (specification.Level > definition.MaximumItemLevel)
        {
            return StarterWeaponProblem.ItemLevel;
        }

        if (specification.Luck && !definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).Any(o => o.OptionType == ItemOptionTypes.Luck))
        {
            return StarterWeaponProblem.NoLuck;
        }

        if (!GameMasterItemFactory.IsValid(definition, specification))
        {
            return StarterWeaponProblem.InvalidOptions;
        }

        // The item as the kit gives it (see OnboardingPlugIn.GiveGoodsAsync), with its requirements at its item level.
        var item = GameMasterItemFactory.CreateItem(definition, specification);
        var unmet = PlayerItemExtensions.UnmetRequirements(attributes, item, configuration);
        if (unmet.Count == 0)
        {
            return StarterWeaponProblem.None;
        }

        return unmet.Any(r => r.Attr == Stats.Level) ? StarterWeaponProblem.CharacterLevel : StarterWeaponProblem.Stats;
    }

    /// <summary>
    /// The attributes of a character of the class which was just created: the base values of its class, without items.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="characterClass">The class of the new character.</param>
    /// <returns>The attributes; the caller disposes them.</returns>
    internal static ItemAwareAttributeSystem CreateNewCharacterAttributes(GameConfiguration configuration, CharacterClass characterClass)
    {
        var character = new NewCharacter { CharacterClass = characterClass };
        foreach (var attribute in characterClass.StatAttributes.DistinctBy(a => a.Attribute))
        {
            if (attribute.Attribute is { } definition)
            {
                character.Attributes.Add(new StatAttribute(definition, attribute.BaseValue));
            }
        }

        return new ItemAwareAttributeSystem(new NewAccount(), character, configuration);
    }

    private sealed class NewAccount : Account
    {
        public NewAccount()
        {
            this.Attributes = new List<StatAttribute>();
        }
    }

    private sealed class NewCharacter : Character
    {
        public NewCharacter()
        {
            this.Attributes = new List<StatAttribute>();
        }
    }
}
