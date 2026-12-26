// <copyright file="ConsistentVietnameseNamesUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Updates Vietnamese captions to one consistent name per entity on Season 6, Season 9 and Arena databases.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8D5A2C41-7F3E-4B19-9A62-1C4E8D2F5A90")]
public class ConsistentVietnameseNamesUpdatePlugInSeason6 : ConsistentVietnameseNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
