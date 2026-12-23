// <copyright file="HigherRefineStoneConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a Higher Refine Stone, which has a chance of 80 percent.</summary>
[Guid("A9F58DF6-06DB-4187-B386-9F00382333EE")]
[PlugIn]
public class HigherRefineStoneConsumeHandlerPlugIn : RefineStoneUpgradeConsumeHandlerPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="HigherRefineStoneConsumeHandlerPlugIn"/> class.</summary>
    public HigherRefineStoneConsumeHandlerPlugIn()
        : base(0.8)
    {
    }

    /// <inheritdoc />
    public override ItemIdentifier Key => new(14, 44);
}
