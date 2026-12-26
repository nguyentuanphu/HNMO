// <copyright file="PandoraPickRepairMaxDurabilityUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="PandoraPickRepairMaxDurabilityUpdatePlugInBase"/> for Classic 0.97d data.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.PandoraPickRepairMaxDurabilityUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.PandoraPickRepairMaxDurabilityUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("E39B7C04-5D12-4A8E-B641-9F20A5C8D371")]
public class PandoraPickRepairMaxDurabilityUpdatePlugIn097d : PandoraPickRepairMaxDurabilityUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
