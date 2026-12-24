// <copyright file="ConvertFixedItemOptionsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Converts the fixed item option rules on databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Name), Description = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CA746507-D17A-45F4-862A-AB25E4AD33E8")]
public class ConvertFixedItemOptionsUpdatePlugIn097d : ConvertFixedItemOptionsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
