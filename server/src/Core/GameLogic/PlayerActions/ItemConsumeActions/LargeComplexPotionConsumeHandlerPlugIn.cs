// <copyright file="LargeComplexPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a large complex potion.</summary>
[Guid("F5A8C0C4-7960-4815-83C2-F57339CD6FE2")]
[PlugIn]
public class LargeComplexPotionConsumeHandlerPlugIn : ComplexPotionConsumeHandlerPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="LargeComplexPotionConsumeHandlerPlugIn"/> class.</summary>
    public LargeComplexPotionConsumeHandlerPlugIn()
        : base(PotionSize.Large, 100)
    {
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the number of the item. The spec has none.</remarks>
    public override ItemIdentifier Key => new(14, 40);
}
