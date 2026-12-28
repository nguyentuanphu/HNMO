// <copyright file="EnumField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Dropdown select field for non-flags <typeparamref name="TEnum"/> (§2.1.3).</summary>
/// <typeparam name="TEnum">The enum type.</typeparam>
public class EnumField<TEnum> : NotifyableInputBase<TEnum>
    where TEnum : struct, Enum
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "select");
        builder.AddAttribute(1, "class", $"form-select {this.CssClass}");
        builder.AddAttribute(2, "value", this.CurrentValueAsString);
        builder.AddAttribute(3, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));

        var seq = 4;
        foreach (var val in Enum.GetValues<TEnum>())
        {
            builder.OpenElement(seq++, "option");
            builder.AddAttribute(seq++, "value", val.ToString());
            builder.AddContent(seq++, val.ToString());
            builder.CloseElement();
        }

        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out TEnum result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (Enum.TryParse(value, ignoreCase: true, out result))
        {
            validationErrorMessage = null;
            return true;
        }

        validationErrorMessage = $"Invalid {typeof(TEnum).Name} value.";
        return false;
    }
}
