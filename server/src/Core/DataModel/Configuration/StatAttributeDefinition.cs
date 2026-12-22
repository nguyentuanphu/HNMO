// <copyright file="StatAttributeDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;

/// <summary>
/// A stat which the characters of a class have.
/// </summary>
[Cloneable]
public partial class StatAttributeDefinition
{
    private AttributeDefinition? _attribute;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttributeDefinition"/> class.
    /// </summary>
    public StatAttributeDefinition()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttributeDefinition"/> class.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="baseValue">The base value.</param>
    /// <param name="increasableByPlayer">Whether the player can increase the stat.</param>
    public StatAttributeDefinition(AttributeDefinition attribute, float baseValue, bool increasableByPlayer)
    {
        // Inherited classes can override the property, so the constructor must not use it.
        this._attribute = attribute;
        this.BaseValue = baseValue;
        this.IncreasableByPlayer = increasableByPlayer;
    }

    /// <summary>Gets or sets the attribute.</summary>
    public virtual AttributeDefinition? Attribute
    {
        get => this._attribute;
        set => this._attribute = value;
    }

    /// <summary>Gets or sets the base value.</summary>
    public float BaseValue { get; set; }

    /// <summary>Gets or sets a value indicating whether the player can increase the stat.</summary>
    public bool IncreasableByPlayer { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Attribute}: {this.BaseValue}";
}
