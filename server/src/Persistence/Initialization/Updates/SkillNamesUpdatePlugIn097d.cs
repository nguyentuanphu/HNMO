// <copyright file="SkillNamesUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Brings the corrected names of the skills to databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SkillNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.SkillNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C4E92A36-81D7-4F5B-B0E3-29A7F6051D8C")]
public class SkillNamesUpdatePlugIn097d : SkillNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
