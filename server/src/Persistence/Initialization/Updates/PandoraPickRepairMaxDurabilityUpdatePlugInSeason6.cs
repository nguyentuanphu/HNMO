// <copyright file="PandoraPickRepairMaxDurabilityUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="PandoraPickRepairMaxDurabilityUpdatePlugInBase"/> for Season 6, Season 9, and Arena data.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.PandoraPickRepairMaxDurabilityUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.PandoraPickRepairMaxDurabilityUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("D74E2A91-6C38-4F1B-9A52-4E81C0D3B726")]
public class PandoraPickRepairMaxDurabilityUpdatePlugInSeason6 : PandoraPickRepairMaxDurabilityUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
