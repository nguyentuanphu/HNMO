// <copyright file="SmallShieldPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a small shield potion.</summary>
[Guid("C403C8D7-9143-42BC-9894-CA285303E17A")]
[PlugIn]
public class SmallShieldPotionConsumeHandlerPlugIn : ShieldPotionConsumeHandlerPlugIn
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the number of the item. The spec has none.</remarks>
    public override ItemIdentifier Key => new(35, 14);

    /// <inheritdoc />
    protected override double Percentage => 20;
}
