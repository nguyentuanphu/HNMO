// <copyright file="EventMonsterValuesUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>The <see cref="EventMonsterValuesUpdatePlugInBase"/> of the Season 6.3, Season 9 and Arena data.</summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.EventMonsterValuesUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.EventMonsterValuesUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("4E1B7C52-90D3-4A6F-8B1E-5C27D9A3F046")]
public class EventMonsterValuesUpdatePlugInSeason6 : EventMonsterValuesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
