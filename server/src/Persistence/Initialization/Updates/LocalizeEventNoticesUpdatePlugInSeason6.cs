// <copyright file="LocalizeEventNoticesUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Upgrades untouched English event and command notices in saved plugin configurations on Season 6, Season 9 and Arena databases.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LocalizeEventNoticesUpdatePlugIn_Name), Description = nameof(PlugInResources.LocalizeEventNoticesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C4F83B12-7E29-4A6D-9B13-5F4E8C210A74")]
public class LocalizeEventNoticesUpdatePlugInSeason6 : LocalizeEventNoticesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
