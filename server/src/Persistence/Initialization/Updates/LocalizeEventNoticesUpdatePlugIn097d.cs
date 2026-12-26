// <copyright file="LocalizeEventNoticesUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Upgrades untouched English event and command notices in saved plugin configurations on Classic 0.97d databases.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LocalizeEventNoticesUpdatePlugIn_Name), Description = nameof(PlugInResources.LocalizeEventNoticesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D5A94C23-8F3A-4B7E-AC24-605F9D321B85")]
public class LocalizeEventNoticesUpdatePlugIn097d : LocalizeEventNoticesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
