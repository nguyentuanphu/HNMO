// <copyright file="ConstValueAttribute.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Model;

/// <summary>The part which isn't generated, because the definition can't be overridden.</summary>
public partial class ConstValueAttribute
{
    private Guid? _idOfMissingDefinition;

    /// <summary>Initializes a new instance of the <see cref="ConstValueAttribute"/> class.</summary>
    /// <param name="value">The value.</param>
    /// <param name="definition">The definition.</param>
    /// <remarks>A constructor which is called by its arguments needs exactly as many parameters.</remarks>
    public ConstValueAttribute(float value, HNMO.AttributeSystem.AttributeDefinition definition)
        : base(value, definition)
    {
    }

    /// <summary>Gets or sets the identifier of the definition.</summary>
    public Guid? DefinitionId
    {
        get => this.Definition.GetStoredId() ?? this._idOfMissingDefinition;
        set
        {
            this._idOfMissingDefinition = value;
            if (this.Definition.GetStoredId() != value)
            {
                this.Definition = null!;
            }
        }
    }

    /// <summary>Gets or sets the stored definition.</summary>
    public AttributeDefinition? RawDefinition
    {
        get => this.Definition as AttributeDefinition;
        set => this.Definition = value!;
    }
}
