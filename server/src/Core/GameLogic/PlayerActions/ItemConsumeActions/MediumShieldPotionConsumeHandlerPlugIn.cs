// <copyright file="MediumShieldPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a medium shield potion.</summary>
[Guid("5205B818-68DE-4639-BA50-85CD285CDC95")]
[PlugIn]
public class MediumShieldPotionConsumeHandlerPlugIn : ShieldPotionConsumeHandlerPlugIn
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the number of the item. The spec has none.</remarks>
    public override ItemIdentifier Key => new(14, 36);

    /// <inheritdoc />
    protected override double Percentage => 40;
}
