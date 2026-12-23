// <copyright file="AppleConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses an apple.</summary>
[Guid("58518298-42BC-48D1-AB07-17A9D83A2103")]
[PlugIn]
public class AppleConsumeHandlerPlugIn : HealthPotionConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(14, 0);

    /// <inheritdoc />
    protected override PotionSize Size => PotionSize.Apple;
}
