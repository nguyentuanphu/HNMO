// <copyright file="ConvertFixedItemOptionsUpdatePlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Converts the fixed item option rules on databases of version 0.75.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Name), Description = nameof(PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("381C7C99-15F7-49D9-881E-00722BBFBA25")]
public class ConvertFixedItemOptionsUpdatePlugIn075 : ConvertFixedItemOptionsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version075.DataInitialization.Id;
}
