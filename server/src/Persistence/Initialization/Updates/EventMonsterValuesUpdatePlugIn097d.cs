// <copyright file="EventMonsterValuesUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>The <see cref="EventMonsterValuesUpdatePlugInBase"/> of the Classic 0.97d data.</summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.EventMonsterValuesUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.EventMonsterValuesUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("A7D30F68-1C5B-4E92-B6D4-08F2E57C9B31")]
public class EventMonsterValuesUpdatePlugIn097d : EventMonsterValuesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
