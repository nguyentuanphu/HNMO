// <copyright file="SmallManaPotionConsumeHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a small mana potion.</summary>
[Guid("A55849BC-7BD7-4444-A35A-F1AC1D48F179")]
[PlugIn]
public class SmallManaPotionConsumeHandler : ManaPotionConsumeHandler
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(4, 14);

    /// <inheritdoc />
    protected override PotionSize Size => PotionSize.Small;
}
