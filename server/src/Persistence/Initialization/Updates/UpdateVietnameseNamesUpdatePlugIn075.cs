// <copyright file="UpdateVietnameseNamesUpdatePlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the Vietnamese names on databases of version 0.75.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9AD3C063-E731-48BB-98F1-A08E79A28655")]
public class UpdateVietnameseNamesUpdatePlugIn075 : UpdateVietnameseNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version075.DataInitialization.Id;
}
