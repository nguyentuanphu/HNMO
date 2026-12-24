// <copyright file="LearnSkillsByLevelPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;

/// <summary>Teaches a character the skills of its class when it has the level.</summary>
/// <remarks>Unconfirmed: a character which has the level already learns them when it comes into the world. Only skills of its own class count.</remarks>
[Guid("C4E2A9B1-7D35-4F60-8A1C-5B93E07D2F16")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LearnSkillsByLevelPlugIn_Name), Description = nameof(PlugInResources.LearnSkillsByLevelPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LearnSkillsByLevelPlugIn : ICharacterLevelUpPlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<LearnSkillsByLevelPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public LearnSkillsByLevelPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => LearnSkillsByLevelPlugInConfiguration.CreateDefault();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        => previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld ? this.CharacterLeveledUpAsync(player) : default;

    /// <inheritdoc />
    public ValueTask CharacterLeveledUpAsync(Player player)
    {
        var settings = this.Configuration ??= LearnSkillsByLevelPlugInConfiguration.CreateDefault();
        return player.ChangeStoredDataAsync(
            () =>
            {
                if (player is not { SkillList: { } skills, Attributes: { } attributes, SelectedCharacter.CharacterClass: { } characterClass })
                {
                    return;
                }

                var level = attributes[Stats.Level];
                foreach (var number in settings.Skills.Where(x => x.MinimumLevel <= level).Select(x => x.SkillNumber))
                {
                    if (player.GameContext.Configuration.Skills.FirstOrDefault(x => x.Number == number) is { } skill && skill.QualifiedCharacters.Contains(characterClass))
                    {
                        // It tells the client. Nothing happens if the character has learned it already.
                        skills.Learn(skill);
                    }
                }
            },
            () => default);
    }
}
