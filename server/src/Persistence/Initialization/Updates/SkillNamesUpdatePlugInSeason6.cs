// <copyright file="SkillNamesUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Brings the corrected names of the skills to databases of Season 6.3, Season 9 and the Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SkillNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.SkillNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7B1D0C5E-3F64-4A0B-9C27-6E58D2A4F913")]
public class SkillNamesUpdatePlugInSeason6 : SkillNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
