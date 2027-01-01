// <copyright file="Row147ExistingServersUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Existing-database update for Season 6.3, Season 9, and Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.Row147ExistingServersUpdatePlugIn_Name), Description = nameof(PlugInResources.Row147ExistingServersUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E1470001-6B4C-4D8A-9F11-1C2D3E4F5A01")]
public class Row147ExistingServersUpdatePlugInSeason6 : Row147ExistingServersUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
