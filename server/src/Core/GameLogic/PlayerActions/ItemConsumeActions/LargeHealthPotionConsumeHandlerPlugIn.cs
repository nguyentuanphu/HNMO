// <copyright file="LargeHealthPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a large healing potion.</summary>
[Guid("5035BBF5-A45D-454F-9D15-4DB6F725DCFB")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LargeHealthPotionConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.LargeHealthPotionConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LargeHealthPotionConsumeHandlerPlugIn : HealthPotionConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(3, 14);

    /// <inheritdoc />
    protected override PotionSize Size => PotionSize.Large;
}
