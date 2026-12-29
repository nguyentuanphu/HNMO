// <copyright file="LearnablesConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets a character learn the skill of a scroll or an orb.</summary>
/// <remarks>
/// Unconfirmed: it's used for each item which has a skill, can't be worn and has no handler of its own, and which key it has.
/// The class and the values are those which the item requires; if the skill names classes, they count too.
/// </remarks>
[Guid("FD86947E-0B94-4490-8158-63B11A61565F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LearnablesConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.LearnablesConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LearnablesConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConsumeAction.AnyWithSkill;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            || player.SkillList is not { } skills
            || this.GetSkill(player, item) is not { } skill
            || skills.ContainsSkill((ushort)skill.Number)
            || !player.CanWear(item)
            || (!Seasons.SeasonRegistry.Get(player.GameContext.Realm).SupportsMasterSkills && skill.MasterDefinition is not null)
            || (skill.QualifiedCharacters.Count > 0 && !skill.QualifiedCharacters.Contains(player.SelectedCharacter!.CharacterClass!)))
        {
            return false;
        }

        skills.Learn(skill);
        player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.SkillLearned, skill.Name));
        return true;
    }

    /// <summary>Gets the skill which an item teaches.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <returns>The skill; <c>null</c> if there is none.</returns>
    protected virtual Skill? GetSkill(Player player, Item item) => item.Definition?.Skill;
}
