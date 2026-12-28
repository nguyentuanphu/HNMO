// <copyright file="DeduplicatePoisonAndIceEffectsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <inheritdoc />
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("1D3F6A8C-4B92-4E7A-8C15-3E2B9D6F4A01")]
public class DeduplicatePoisonAndIceEffectsUpdatePlugInSeason6 : DeduplicatePoisonAndIceEffectsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
