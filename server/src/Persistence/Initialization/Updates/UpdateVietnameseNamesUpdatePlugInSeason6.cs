// <copyright file="UpdateVietnameseNamesUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the Vietnamese names on databases of Season 6, Season 9 and Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3B43658B-8D17-4342-BB33-FE5C454CD5EB")]
public class UpdateVietnameseNamesUpdatePlugInSeason6 : UpdateVietnameseNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
