// <copyright file="AlcoholConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Uses ale. The client shows it in its own way.</summary>
[Guid("7FC2FE02-9215-4AD3-958F-D2279CD84266")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AlcoholConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.AlcoholConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AlcoholConsumeHandlerPlugIn : ApplyMagicEffectConsumeHandlerPlugIn
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the number of the item. The spec has none.</remarks>
    public override ItemIdentifier Key => new(9, 14);

    /// <inheritdoc />
    protected override void OnApplied(Player player, Item item, MagicEffect effect)
        => player.Show<IConsumeSpecialItemPlugIn>(x => x.ConsumeSpecialItemAsync(item, (ushort)Math.Min(ushort.MaxValue, effect.Duration.TotalSeconds)));
}
