// <copyright file="BotGearLevelUpdatePlugInClassic.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Lets the bots of existing Classic databases wear items up to +15.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BotGearLevelUpdatePlugIn_Name), Description = nameof(PlugInResources.BotGearLevelUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0B8E64F1-92AD-4C57-8D3E-7F15C0A6E29B")]
public class BotGearLevelUpdatePlugInClassic : BotGearLevelUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
