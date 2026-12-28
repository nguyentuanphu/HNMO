// <copyright file="NullableShortField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Nullable 16-bit signed integer input field (§2.1.3).</summary>
public class NullableShortField : NotifyableInputBase<short?>
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "number");
        builder.AddAttribute(2, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(3, "value", BindConverter.FormatValue(this.CurrentValue, CultureInfo.InvariantCulture));
        builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out short? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = null;
            validationErrorMessage = null;
            return true;
        }

        if (short.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            result = parsed;
            validationErrorMessage = null;
            return true;
        }

        result = null;
        validationErrorMessage = "Invalid 16-bit integer.";
        return false;
    }
}
