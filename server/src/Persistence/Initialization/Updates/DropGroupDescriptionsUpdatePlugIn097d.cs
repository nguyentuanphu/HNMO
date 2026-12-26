// <copyright file="DropGroupDescriptionsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Replaces untouched English drop group descriptions on databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DropGroupDescriptionsUpdatePlugIn_Name), Description = nameof(PlugInResources.DropGroupDescriptionsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9B4C7A32-8D5F-4E2C-AB3E-6F9D2E5C8B01")]
public class DropGroupDescriptionsUpdatePlugIn097d : DropGroupDescriptionsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
