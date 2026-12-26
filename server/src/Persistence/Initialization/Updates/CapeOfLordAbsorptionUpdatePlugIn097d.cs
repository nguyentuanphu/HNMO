// <copyright file="CapeOfLordAbsorptionUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="CapeOfLordAbsorptionUpdatePlugInBase"/> of the Classic 0.97d data.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.CapeOfLordAbsorptionUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.CapeOfLordAbsorptionUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("D27F5A81-0B6E-4C93-9E14-3A85C6F1B70D")]
public class CapeOfLordAbsorptionUpdatePlugIn097d : CapeOfLordAbsorptionUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
