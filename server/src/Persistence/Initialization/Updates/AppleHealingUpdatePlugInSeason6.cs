// <copyright file="AppleHealingUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="AppleHealingUpdatePlugInBase"/> of the Season 6, Season 9 and Arena data.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.AppleHealingUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.AppleHealingUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("0A6E3D71-2B94-4F5C-BD18-E3C7F1A28844")]
public class AppleHealingUpdatePlugInSeason6 : AppleHealingUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
