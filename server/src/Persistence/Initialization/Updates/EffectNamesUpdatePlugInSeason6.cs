// <copyright file="EffectNamesUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Brings the corrected names of the magic effects to databases of Season 6.3, Season 9 and the Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EffectNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.EffectNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F18B4C62-9E03-47DA-A5C7-10D36E8F2B94")]
public class EffectNamesUpdatePlugInSeason6 : EffectNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
