// <copyright file="CrestOfMonarchPriceUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// The same price as <see cref="CrestOfMonarchPriceUpdatePlugIn"/> for databases of Classic 0.97d, which has the item, too.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.CrestOfMonarchPriceUpdatePlugIn_Name),
    Description = nameof(PlugInResources.CrestOfMonarchPriceUpdatePlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("F18A4C27-03DE-4B65-8C9F-5E7720D1B3A6")]
public class CrestOfMonarchPriceUpdatePlugIn097d : CrestOfMonarchPriceUpdatePlugIn
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
