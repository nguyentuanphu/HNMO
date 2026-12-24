// <copyright file="ConvertFixedItemOptionsUpdatePlugIn095d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Converts the fixed item option rules on databases of version 0.95d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Name), Description = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EA1EEC1D-B21F-439A-BEED-F6665478E1E5")]
public class ConvertFixedItemOptionsUpdatePlugIn095d : ConvertFixedItemOptionsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version095d.DataInitialization.Id;
}
