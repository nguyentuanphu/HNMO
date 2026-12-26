// <copyright file="DropGroupDescriptionsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Replaces untouched English drop group descriptions on databases of Season 6, Season 9 and Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DropGroupDescriptionsUpdatePlugIn_Name), Description = nameof(PlugInResources.DropGroupDescriptionsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8A3B6F21-7C4E-4D1B-9A2F-5E8C1D4B7A90")]
public class DropGroupDescriptionsUpdatePlugInSeason6 : DropGroupDescriptionsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
