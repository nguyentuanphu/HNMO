// <copyright file="NullableByteField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Nullable byte numeric input field (§2.1.3).</summary>
public class NullableByteField : NotifyableInputBase<byte?>
{
    /// <summary>Gets or sets the minimum allowed value.</summary>
    [Parameter]
    public byte Min { get; set; } = byte.MinValue;

    /// <summary>Gets or sets the maximum allowed value.</summary>
    [Parameter]
    public byte Max { get; set; } = byte.MaxValue;

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "number");
        builder.AddAttribute(2, "min", this.Min);
        builder.AddAttribute(3, "max", this.Max);
        builder.AddAttribute(4, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(5, "value", BindConverter.FormatValue(this.CurrentValue, CultureInfo.InvariantCulture));
        builder.AddAttribute(6, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out byte? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = null;
            validationErrorMessage = null;
            return true;
        }

        if (byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= this.Min && parsed <= this.Max)
        {
            result = parsed;
            validationErrorMessage = null;
            return true;
        }

        result = null;
        validationErrorMessage = $"Value must be a byte between {this.Min} and {this.Max}.";
        return false;
    }
}
