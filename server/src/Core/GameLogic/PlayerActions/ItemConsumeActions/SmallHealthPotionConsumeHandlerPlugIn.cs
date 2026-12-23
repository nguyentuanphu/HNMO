// <copyright file="SmallHealthPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a small healing potion.</summary>
[Guid("BF28D5A4-D97E-44AA-88CB-D448B1BF7A75")]
[PlugIn]
public class SmallHealthPotionConsumeHandlerPlugIn : HealthPotionConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(14, 1);

    /// <inheritdoc />
    protected override PotionSize Size => PotionSize.Small;
}
