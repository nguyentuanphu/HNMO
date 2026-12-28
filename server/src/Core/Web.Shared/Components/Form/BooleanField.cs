// <copyright file="BooleanField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Boolean checkbox field for <c>AutoFields</c> (§2.1.3).</summary>
public class BooleanField : NotifyableInputBase<bool>
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "checkbox");
        builder.AddAttribute(2, "class", $"form-check-input {this.CssClass}");
        builder.AddAttribute(3, "checked", BindConverter.FormatValue(this.CurrentValue));
        builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<bool>(this, v => this.CurrentValue = v, this.CurrentValue));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out bool result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (bool.TryParse(value, out result))
        {
            validationErrorMessage = null;
            return true;
        }

        validationErrorMessage = "Invalid boolean value.";
        return false;
    }
}
