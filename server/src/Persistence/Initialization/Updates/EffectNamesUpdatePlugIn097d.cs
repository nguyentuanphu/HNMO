// <copyright file="EffectNamesUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Brings the corrected names of the magic effects to databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EffectNamesUpdatePlugIn_Name), Description = nameof(PlugInResources.EffectNamesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3D7A95E1-0C46-4B2F-8E19-6FA2D5B8C370")]
public class EffectNamesUpdatePlugIn097d : EffectNamesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
