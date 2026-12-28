// <copyright file="TimeZoneIdField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>System time-zone identifier selector (§2.1.3).</summary>
public class TimeZoneIdField : NotifyableInputBase<string>
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "select");
        builder.AddAttribute(1, "class", $"form-select {this.CssClass}");
        builder.AddAttribute(2, "value", this.CurrentValue);
        builder.AddAttribute(3, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));

        foreach (var tz in TimeZoneInfo.GetSystemTimeZones())
        {
            builder.OpenElement(4, "option");
            builder.AddAttribute(5, "value", tz.Id);
            builder.AddContent(6, tz.DisplayName);
            builder.CloseElement();
        }

        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out string result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = value ?? string.Empty;
        validationErrorMessage = null;
        return true;
    }
}
