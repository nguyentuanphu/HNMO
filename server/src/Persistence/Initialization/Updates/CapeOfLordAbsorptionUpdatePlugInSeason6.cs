// <copyright file="CapeOfLordAbsorptionUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="CapeOfLordAbsorptionUpdatePlugInBase"/> of the Season 6 data, which Season 9 and the Arena use, too.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.CapeOfLordAbsorptionUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.CapeOfLordAbsorptionUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("6E1D9B34-52C7-4F08-A3D6-C81F4B70E295")]
public class CapeOfLordAbsorptionUpdatePlugInSeason6 : CapeOfLordAbsorptionUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
