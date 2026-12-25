// <copyright file="BoxOfKundunItemsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects two boxes of Kundun on databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BoxOfKundunItemsUpdatePlugIn_Name), Description = nameof(PlugInResources.BoxOfKundunItemsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B36F0A92-6E18-4D75-A8C4-0F91D7E25B3C")]
public class BoxOfKundunItemsUpdatePlugIn097d : BoxOfKundunItemsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
