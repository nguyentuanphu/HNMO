// <copyright file="BotIncludeBotsInLoadUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Sets <c>IncludeBotsInLoadIndicators</c> to <c>false</c> once in existing Season 6.3, Season 9 and Arena databases.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BotIncludeBotsInLoadUpdatePlugIn_Name), Description = nameof(PlugInResources.BotIncludeBotsInLoadUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B4E8A12C-7D3F-4B9A-9E12-6C4D8F0A3B51")]
public class BotIncludeBotsInLoadUpdatePlugIn : BotIncludeBotsInLoadUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
