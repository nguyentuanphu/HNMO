// <copyright file="UnlearnableMasterSkills.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>
/// Takes away the learned master skills which the character's class can't learn, e.g. because an update took the node out of
/// the realm's master tree, and gives their master points back.
/// </summary>
public static class UnlearnableMasterSkills
{
    /// <summary>
    /// Removes the learned master skills which the class of the character isn't qualified for (the rule
    /// <c>AddMasterPointAction</c> checks when a node is learned) and adds their levels to
    /// <see cref="Character.MasterLevelUpPoints"/>; each level took one point.
    /// </summary>
    /// <param name="character">The character, before its skill list is created.</param>
    /// <param name="context">The persistence context which deletes the removed rows.</param>
    /// <returns>The removed skill numbers and the refunded points.</returns>
    public static async ValueTask<(IReadOnlyList<short> Skills, int RefundedPoints)> RefundAsync(Character character, IContext context)
    {
        if (character.CharacterClass is not { } characterClass)
        {
            return ([], 0);
        }

        var entries = character.LearnedSkills
            .Where(entry => entry.Skill is { MasterDefinition: not null } skill && !skill.QualifiedCharacters.Contains(characterClass))
            .ToList();
        if (entries.Count == 0)
        {
            return ([], 0);
        }

        var refunded = entries.Sum(entry => Math.Max(0, entry.Level));
        foreach (var entry in entries)
        {
            character.LearnedSkills.Remove(entry);
            await context.DeleteAsync(entry).ConfigureAwait(false);
        }

        character.MasterLevelUpPoints = (int)Math.Min((long)character.MasterLevelUpPoints + refunded, int.MaxValue);
        return (entries.Select(entry => entry.Skill!.Number).ToList(), refunded);
    }
}
