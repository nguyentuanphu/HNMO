// <copyright file="UpdateVietnameseNamesUpdatePlugIn095d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the Vietnamese names on databases of version 0.95d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("81EAFAA3-D03D-4AD3-B781-FB3D8FC1304B")]
public class UpdateVietnameseNamesUpdatePlugIn095d : UpdateVietnameseNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version095d.DataInitialization.Id;
}
