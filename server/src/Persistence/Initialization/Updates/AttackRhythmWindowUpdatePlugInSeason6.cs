// <copyright file="AttackRhythmWindowUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="AttackRhythmWindowUpdatePlugInBase"/> for the databases of Season 6.3, Season 9 and Arena.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.AttackRhythmWindowUpdatePlugIn_Name),
    Description = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.AttackRhythmWindowUpdatePlugIn_Description),
    ResourceType = typeof(HNMO.Persistence.Initialization.Properties.PlugInResources))]
[Guid("48887BA9-1FF6-4A9A-842E-C3B0A99E8749")]
public class AttackRhythmWindowUpdatePlugInSeason6 : AttackRhythmWindowUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
