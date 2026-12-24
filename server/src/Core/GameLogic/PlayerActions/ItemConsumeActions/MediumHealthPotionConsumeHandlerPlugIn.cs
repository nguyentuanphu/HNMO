// <copyright file="MediumHealthPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a medium healing potion.</summary>
[Guid("2ED0A431-B562-4097-AAE4-C972074BDCBA")]
[PlugIn]
public class MediumHealthPotionConsumeHandlerPlugIn : HealthPotionConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(2, 14);

    /// <inheritdoc />
    protected override PotionSize Size => PotionSize.Medium;
}
