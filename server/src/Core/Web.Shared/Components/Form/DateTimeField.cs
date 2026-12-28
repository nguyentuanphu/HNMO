// <copyright file="DateTimeField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary><see cref="DateTime"/> input field for <c>AutoFields</c> (§2.1.3).</summary>
public class DateTimeField : NotifyableInputBase<DateTime>
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "datetime-local");
        builder.AddAttribute(2, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(3, "value", this.FormatValueAsString(this.CurrentValue));
        builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override string FormatValueAsString(DateTime value)
        => value.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out DateTime result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result))
        {
            validationErrorMessage = null;
            return true;
        }

        validationErrorMessage = "Invalid date/time.";
        return false;
    }
}
