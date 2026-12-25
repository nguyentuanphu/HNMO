// <copyright file="UpdateVietnameseNamesUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the Vietnamese names on databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6EF27D83-A31F-4A1A-ADB1-04B2B673CAEC")]
public class UpdateVietnameseNamesUpdatePlugIn097d : UpdateVietnameseNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
