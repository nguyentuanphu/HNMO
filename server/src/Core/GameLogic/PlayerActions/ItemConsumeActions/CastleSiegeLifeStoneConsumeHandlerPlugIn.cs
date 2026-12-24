// <copyright file="CastleSiegeLifeStoneConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Sets up a life stone in the castle siege.</summary>
[Guid("DBF4B0D3-1A6B-4A7B-8D2E-A4440F0E7B79")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeLifeStoneConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeLifeStoneConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public sealed class CastleSiegeLifeStoneConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private const byte LifeStoneLevel = 1;

    /// <inheritdoc />
    public override ItemIdentifier Key => new(11, 13);

    /// <inheritdoc />
    /// <remarks>The item is only used up if the stone stands.</remarks>
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
        => item.Level == LifeStoneLevel
            && await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            && CastleSiegePlugIn.GetContext(player.GameContext) is { } siege
            && await siege.Battle.SetUpLifeStoneAsync(player).ConfigureAwait(false);
}
