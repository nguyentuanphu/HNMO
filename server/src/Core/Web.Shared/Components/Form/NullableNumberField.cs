// <copyright file="NullableNumberField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Nullable generic numeric input field for <typeparamref name="TNumber"/> (§2.1.3).</summary>
/// <typeparam name="TNumber">The numeric type.</typeparam>
public class NullableNumberField<TNumber> : NotifyableInputBase<TNumber?>
    where TNumber : struct, INumber<TNumber>
{
    /// <summary>Gets or sets the optional minimum allowed value.</summary>
    [Parameter]
    public TNumber? Min { get; set; }

    /// <summary>Gets or sets the optional maximum allowed value.</summary>
    [Parameter]
    public TNumber? Max { get; set; }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "number");
        builder.AddAttribute(2, "step", "any");
        builder.AddAttribute(3, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(4, "value", this.FormatValueAsString(this.CurrentValue));
        builder.AddAttribute(5, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override string? FormatValueAsString(TNumber? value)
        => value?.ToString(null, CultureInfo.InvariantCulture);

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out TNumber? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = null;
            validationErrorMessage = null;
            return true;
        }

        if (TNumber.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
        {
            if (this.Min is { } min && parsed < min)
            {
                result = null;
                validationErrorMessage = $"Value must be at least {min}.";
                return false;
            }

            if (this.Max is { } max && parsed > max)
            {
                result = null;
                validationErrorMessage = $"Value must be at most {max}.";
                return false;
            }

            result = parsed;
            validationErrorMessage = null;
            return true;
        }

        result = null;
        validationErrorMessage = "Invalid numeric value.";
        return false;
    }
}
