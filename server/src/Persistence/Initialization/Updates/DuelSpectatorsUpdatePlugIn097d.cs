// <copyright file="DuelSpectatorsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>The <see cref="DuelSpectatorsUpdatePlugInBase"/> of the Classic 0.97d data.</summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.DuelSpectatorsUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.DuelSpectatorsUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("8F901C2A-82F1-416A-A2C4-DC5D579C95E3")]
public class DuelSpectatorsUpdatePlugIn097d : DuelSpectatorsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
