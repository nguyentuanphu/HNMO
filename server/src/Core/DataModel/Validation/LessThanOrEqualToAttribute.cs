// <copyright file="LessThanOrEqualToAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Validation;

/// <summary>
/// Requires that a value is not greater than the value of another property.
/// </summary>
/// <param name="otherProperty">The name of the other property.</param>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class LessThanOrEqualToAttribute(string otherProperty) : ValidationAttribute("{0} must be less than or equal to {1}.")
{
    /// <summary>Gets the name of the other property.</summary>
    public string OtherProperty { get; } = otherProperty;

    /// <inheritdoc />
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (validationContext.ObjectType.GetProperty(this.OtherProperty) is not { } property)
        {
            return new($"Unknown property: {this.OtherProperty}.");
        }

        var otherValue = property.GetValue(validationContext.ObjectInstance);
        if (value is not IComparable comparable || otherValue is null || comparable.CompareTo(otherValue) <= 0)
        {
            return ValidationResult.Success;
        }

        return new(
            $"'{validationContext.DisplayName}' ({value}) must be less than or equal to '{this.OtherProperty}' ({otherValue}).",
            [validationContext.MemberName ?? string.Empty, this.OtherProperty]);
    }
}
