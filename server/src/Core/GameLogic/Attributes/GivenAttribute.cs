// <copyright file="GivenAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Attributes;

using HNMO.AttributeSystem;

/// <summary>An attribute whose value the game gives, for example whether a character stands at a safe place.</summary>
/// <remarks>
/// The class of a character can have it as a stat of its own. Then it's stored with the character, and the stat gets the value, because
/// nothing can be added to a stat. Otherwise it's an element of a calculated attribute.
/// </remarks>
internal sealed class GivenAttribute
{
    private readonly SimpleElement _element = new();
    private readonly StatAttribute? _stat;

    /// <summary>Initializes a new instance of the <see cref="GivenAttribute"/> class. Its value is 0, whatever was stored.</summary>
    /// <param name="attributes">The attributes of the character.</param>
    /// <param name="definition">The attribute.</param>
    public GivenAttribute(HNMO.AttributeSystem.AttributeSystem attributes, AttributeDefinition definition)
    {
        this._stat = attributes.GetOrCreateAttribute(definition) as StatAttribute;
        if (this._stat is null)
        {
            attributes.AddElement(this._element, definition);
        }
        else
        {
            this._stat.Value = 0;
        }
    }

    /// <summary>Gets or sets the value.</summary>
    public float Value
    {
        get => this._stat?.Value ?? this._element.Value;
        set
        {
            if (this._stat is null)
            {
                this._element.Value = value;
            }
            else
            {
                this._stat.Value = value;
            }
        }
    }
}
