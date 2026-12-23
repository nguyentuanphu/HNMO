// <copyright file="GoldenArcherRegistrationStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items.ItemRegistration;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.NPC;

/// <summary>Registers Renas at the Golden Archer.</summary>
[Guid("43A3B5CA-9E4B-4E3F-8C7F-854BC50E0C49")]
[PlugIn]
public class GoldenArcherRegistrationStrategy : BaseItemRegistrationStrategy
{
    /// <inheritdoc />
    public override short NpcNumber => 236;

    /// <inheritdoc />
    public override AttributeDefinition? TargetStat => Stats.RegisteredRenas;

    /// <inheritdoc />
    public override AttributeDefinition? TargetTotalStat => Stats.TotalRegisteredRenas;

    /// <inheritdoc />
    public override ValueTask OpenDialogAsync(Player player)
        => player.InvokeViewPlugInAsync<IItemRegistrationResultPlugIn>(x => x.RegistrationResultAsync(this.NpcNumber, ItemRegistrationOperation.OpenRegistrationDialog));
}
