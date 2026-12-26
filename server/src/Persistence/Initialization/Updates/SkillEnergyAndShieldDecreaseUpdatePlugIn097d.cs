// <copyright file="SkillEnergyAndShieldDecreaseUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The <see cref="SkillEnergyAndShieldDecreaseUpdatePlugIn"/> of the Classic 0.97d data. Classic takes its skills from the data of Season 6.3,
/// so an existing database had the wrong energy of Cometfall and Inferno, too.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.SkillEnergyAndShieldDecreaseUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.SkillEnergyAndShieldDecreaseUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("FD71285F-76A4-4355-9383-0612FCE2AFD5")]
public class SkillEnergyAndShieldDecreaseUpdatePlugIn097d : SkillEnergyAndShieldDecreaseUpdatePlugIn
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
