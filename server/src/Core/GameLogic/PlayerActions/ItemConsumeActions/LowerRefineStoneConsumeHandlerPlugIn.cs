// <copyright file="LowerRefineStoneConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Lower Refine Stone, which has a chance of 20 percent.</summary>
[Guid("71380E37-7AA9-447A-8A83-D08B676E55E1")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LowerRefineStoneConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.LowerRefineStoneConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LowerRefineStoneConsumeHandlerPlugIn : RefineStoneUpgradeConsumeHandlerPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="LowerRefineStoneConsumeHandlerPlugIn"/> class.</summary>
    public LowerRefineStoneConsumeHandlerPlugIn()
        : base(0.2)
    {
    }

    /// <inheritdoc />
    public override ItemIdentifier Key => new(43, 14);
}
