// <copyright file="ConvertFixedItemOptionsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Converts the fixed item option rules on databases of Season 6, Season 9 and Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Name), Description = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("80193F2A-CA4D-4A07-8931-41AD543DD0D0")]
public class ConvertFixedItemOptionsUpdatePlugInSeason6 : ConvertFixedItemOptionsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
