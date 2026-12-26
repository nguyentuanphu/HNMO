// <copyright file="BoxOfKundunItemsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects two boxes of Kundun on databases of Season 6.3, Season 9 and the Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BoxOfKundunItemsUpdatePlugIn_Name), Description = nameof(PlugInResources.BoxOfKundunItemsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1E7D35B8-94A2-4C60-B1F9-52D8E06C3A74")]
public class BoxOfKundunItemsUpdatePlugInSeason6 : BoxOfKundunItemsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
