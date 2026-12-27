// <copyright file="DeduplicateMapSpawnsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <inheritdoc />
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("6C8E1A3D-9F02-4B5E-A123-7D8E9F0A1B11")]
public class DeduplicateMapSpawnsUpdatePlugInSeason6 : DeduplicateMapSpawnsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
