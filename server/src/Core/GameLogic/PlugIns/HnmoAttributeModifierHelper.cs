// <copyright file="HnmoAttributeModifierHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>Maintains dynamic additive attribute modifiers per player for feature plug-ins (guilds, marriage, etc.).</summary>
internal sealed class HnmoAttributeModifierHelper
{
    private readonly List<(IElement Element, AttributeDefinition Target)> _elements = [];

    /// <summary>Removes all previously applied elements from <paramref name="attributes"/>.</summary>
    /// <param name="attributes">The player's attribute system.</param>
    public void Clear(ItemAwareAttributeSystem? attributes)
    {
        if (attributes is not null)
        {
            foreach (var (element, target) in this._elements)
            {
                attributes.RemoveElement(element, target);
            }
        }

        this._elements.Clear();
    }

    /// <summary>Replaces all active modifiers with a fresh set of bonuses.</summary>
    /// <param name="attributes">The player's attribute system.</param>
    /// <param name="expPercent">Experience rate bonus in percent (e.g. 5 adds 0.05).</param>
    /// <param name="zenPercent">Zen drop rate bonus in percent (e.g. 10 adds 0.10).</param>
    /// <param name="defense">Flat defense bonus added to <see cref="Stats.DefenseBase"/>.</param>
    public void ApplyBonuses(ItemAwareAttributeSystem? attributes, int expPercent, int zenPercent, int defense)
    {
        this.Clear(attributes);
        if (attributes is null)
        {
            return;
        }

        this.AddRaw(attributes, expPercent / 100.0f, Stats.BonusExperienceRate);
        this.AddRaw(attributes, zenPercent / 100.0f, Stats.MoneyAmountRate);
        this.AddRaw(attributes, defense, Stats.DefenseBase);
    }

    private void AddRaw(ItemAwareAttributeSystem attributes, float value, AttributeDefinition target)
    {
        if (value == 0f)
        {
            return;
        }

        var element = new SimpleElement(value, AggregateType.AddRaw);
        attributes.AddElement(element, target);
        this._elements.Add((element, target));
    }
}
