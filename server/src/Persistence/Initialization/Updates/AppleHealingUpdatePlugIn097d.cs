// <copyright file="AppleHealingUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="AppleHealingUpdatePlugInBase"/> of the Classic 0.97d data.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.AppleHealingUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.AppleHealingUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("91C5B2E8-D3F7-4A60-8E29-7B4D0F6A1955")]
public class AppleHealingUpdatePlugIn097d : AppleHealingUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
