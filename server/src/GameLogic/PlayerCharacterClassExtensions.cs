// <copyright file="PlayerCharacterClassExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Extensions for a change of the character class while the character is in the game.
/// </summary>
public static class PlayerCharacterClassExtensions
{
    /// <summary>
    /// Applies a class change of the selected character, which happened while it's in the game (quest
    /// evolution), to the running attribute system. The system is built with the class at the moment of
    /// entering the game, so without this a fresh master class has no master level and no master points
    /// per level up until the next login.
    /// Only the stat attributes and the base values are applied; the attribute combinations of the new
    /// class follow with the next login.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="previousClass">The character class before the change.</param>
    public static void ApplyCharacterClassChange(this Player player, CharacterClass previousClass)
    {
        if (player.SelectedCharacter is not { CharacterClass: { } newClass } character
            || player.Attributes is not { } attributes
            || ReferenceEquals(previousClass, newClass))
        {
            return;
        }

        var missingStats = newClass.StatAttributes
            .Where(a => a.Attribute is not null)
            .DistinctBy(a => a.Attribute)
            .Where(a => character.Attributes.All(c => c.Definition != a.Attribute))
            .ToList();
        foreach (var missingStat in missingStats)
        {
            character.Attributes.Add(player.PersistenceContext.CreateNew<StatAttribute>(missingStat.Attribute!, missingStat.BaseValue));
        }

        foreach (var statAttribute in character.Attributes.Where(a => a.Definition is not null))
        {
            attributes.TryAddStatAttribute(statAttribute);
        }

        // The new values are added first: an attribute which loses its last element is removed from the system.
        var previousValues = previousClass.BaseAttributeValues.ToList();
        var newValues = newClass.BaseAttributeValues.ToList();
        foreach (var newValue in newValues.Where(n => !previousValues.Any(o => IsSame(o, n))))
        {
            attributes.AddElement(newValue, newValue.Definition);
        }

        foreach (var previousValue in previousValues.Where(o => !newValues.Any(n => IsSame(o, n))))
        {
            attributes.RemoveElement(previousValue, previousValue.Definition);
        }

        player.Logger.LogInformation(
            "Character {Name} changed its class in the game from {Previous} to {New}; master level {MasterLevel}, master points per level up {Points}.",
            character.Name,
            previousClass.Name,
            newClass.Name,
            attributes[Stats.MasterLevel],
            attributes[Stats.MasterPointsPerLevelUp]);

        static bool IsSame(ConstValueAttribute left, ConstValueAttribute right)
            => left.Definition == right.Definition && left.Value.Equals(right.Value) && left.AggregateType == right.AggregateType;
    }
}
