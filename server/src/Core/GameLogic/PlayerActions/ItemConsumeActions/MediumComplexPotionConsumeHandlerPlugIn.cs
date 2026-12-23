// <copyright file="MediumComplexPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a medium complex potion.</summary>
[Guid("D4ED0E2E-3CAA-4B35-BA17-230E29EC324B")]
[PlugIn]
public class MediumComplexPotionConsumeHandlerPlugIn : ComplexPotionConsumeHandlerPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="MediumComplexPotionConsumeHandlerPlugIn"/> class.</summary>
    public MediumComplexPotionConsumeHandlerPlugIn()
        : base(PotionSize.Medium, 40)
    {
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the number of the item. The spec has none.</remarks>
    public override ItemIdentifier Key => new(14, 39);
}
