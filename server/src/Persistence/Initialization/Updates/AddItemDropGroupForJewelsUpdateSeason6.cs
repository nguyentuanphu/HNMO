// <copyright file="AddItemDropGroupForJewelsUpdateSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// This update creates a specific item drop group for jewels with a default chance of 5%.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.AddItemDropGroupForJewelsUpdate075_Name), Description = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.AddItemDropGroupForJewelsUpdate075_Description), ResourceType = typeof(HNMO.Persistence.Initialization.Properties.PlugInResources))]
[Guid("F958CC5B-C1E6-4F67-B48D-4BF75EC5CAA8")]
public class AddItemDropGroupForJewelsUpdateSeason6 : AddItemDropGroupForJewelsUpdate075
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        this.CreateDropItemGroupForJewels(context, gameConfiguration, 1, VersionSeasonSix.Maps.LandOfTrials.Number, LocalizedString.FromResource(() => DropGroupDescriptions.JewelOfGuardian));

        await base.ApplyAsync(context, gameConfiguration).ConfigureAwait(false);
        this.AddJewelToItemDrop(gameConfiguration, 4, null, "Jewel of Creation");
        this.AddJewelToItemDrop(gameConfiguration, 1, VersionSeasonSix.Maps.LandOfTrials.Number, "Jewel of Guardian");
    }
}