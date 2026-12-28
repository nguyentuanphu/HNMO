// <copyright file="BotIncludeBotsInLoadUpdatePlugInClassic.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Sets <c>IncludeBotsInLoadIndicators</c> to <c>false</c> once in existing Classic databases.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BotIncludeBotsInLoadUpdatePlugIn_Name), Description = nameof(PlugInResources.BotIncludeBotsInLoadUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C9F1B23D-8E4A-4C0B-AF23-7D5E9A1B4C62")]
public class BotIncludeBotsInLoadUpdatePlugInClassic : BotIncludeBotsInLoadUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
