// <copyright file="PowerUpDefinitionValue.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Model;

using HNMO.AttributeSystem;

/// <summary>The part which isn't generated. The constant value has no table, but two columns.</summary>
public partial class PowerUpDefinitionValue
{
    /// <summary>Initializes a new instance of the <see cref="PowerUpDefinitionValue"/> class.</summary>
    public PowerUpDefinitionValue()
    {
        this.ConstantValue = new SimpleElement();
    }

    /// <summary>Gets or sets the constant value.</summary>
    /// <remarks>A <see cref="SimpleElement"/> ignores very small changes, so that another value gets a new one.</remarks>
    public float Value
    {
        get => this.ConstantValue.Value;
        set
        {
            if (!this.ConstantValue.Value.Equals(value))
            {
                this.ConstantValue = new SimpleElement(value, this.ConstantValue.AggregateType);
            }
        }
    }

    /// <summary>Gets or sets how the constant value is added.</summary>
    public AggregateType AggregateType
    {
        get => this.ConstantValue.AggregateType;
        set => this.ConstantValue.AggregateType = value;
    }
}
