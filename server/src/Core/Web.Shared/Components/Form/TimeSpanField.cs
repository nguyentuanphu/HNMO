// <copyright file="TimeSpanField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary><see cref="TimeSpan"/> input field for <c>AutoFields</c> (§2.1.3).</summary>
public class TimeSpanField : NotifyableInputBase<TimeSpan>
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "text");
        builder.AddAttribute(2, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(3, "value", this.FormatValueAsString(this.CurrentValue));
        builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override string FormatValueAsString(TimeSpan value)
        => value.ToString("c", CultureInfo.InvariantCulture);

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out TimeSpan result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out result))
        {
            validationErrorMessage = null;
            return true;
        }

        validationErrorMessage = "Invalid TimeSpan.";
        return false;
    }
}
