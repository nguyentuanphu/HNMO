// <copyright file="DuelSpectatorsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>The <see cref="DuelSpectatorsUpdatePlugInBase"/> of the Season 6.3, Season 9 and Arena data.</summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.DuelSpectatorsUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.DuelSpectatorsUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("28E9D368-165C-40B5-8D48-E21F6B8CF7DA")]
public class DuelSpectatorsUpdatePlugInSeason6 : DuelSpectatorsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
