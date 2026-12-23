// <copyright file="ShieldPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;

/// <summary>Uses a potion for the shield.</summary>
public abstract class ShieldPotionConsumeHandlerPlugIn : RecoverConsumeHandlerPlugIn, IItemConsumeHandlerPlugIn
{
    /// <summary>Gets the recovered part of the shield, in percent.</summary>
    protected abstract double Percentage { get; }

    /// <inheritdoc />
    protected override AttributeDefinition CurrentAttribute => Stats.CurrentShield;

    /// <inheritdoc />
    protected override AttributeDefinition MaximumAttribute => Stats.MaximumShield;

    /// <inheritdoc />
    public sealed override object CreateDefaultConfig() => Potions.CreateShield(this.Percentage);
}
