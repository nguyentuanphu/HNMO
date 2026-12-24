// <copyright file="SummoningOrbConsumeHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Lets a character learn to summon a monster. The level of the orb says which one.</summary>
/// <remarks>Unconfirmed: the number of the item, and that the skills from 30 to 36 belong to the levels from 0 to 6.</remarks>
[Guid("71C8E542-4868-487E-BC92-0B7CC7CAEC8B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SummoningOrbConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.SummoningOrbConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SummoningOrbConsumeHandlerPlugIn : LearnablesConsumeHandlerPlugIn
{
    private const int FirstSkill = 30;

    /// <inheritdoc />
    public override ItemIdentifier Key => new(11, 12);

    /// <inheritdoc />
    protected override Skill? GetSkill(Player player, Item item) => player.GameContext.Configuration.Skills.FirstOrDefault(x => x.Number == FirstSkill + item.Level);
}
