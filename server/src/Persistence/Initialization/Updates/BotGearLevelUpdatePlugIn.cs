// <copyright file="BotGearLevelUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Lets the bots of existing Season 6.3, Season 9 and Arena databases wear items up to +15.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BotGearLevelUpdatePlugIn_Name), Description = nameof(PlugInResources.BotGearLevelUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D27A5B90-3C84-4F16-A6E1-58B0F92C7D43")]
public class BotGearLevelUpdatePlugIn : BotGearLevelUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
