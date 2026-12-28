// <copyright file="EnumSelect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Dropdown selector for enum values (§2.1.3).</summary>
/// <typeparam name="TEnum">The enum type.</typeparam>
public sealed class EnumSelect<TEnum> : InputSelect<TEnum>
    where TEnum : struct, Enum
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "select");
        builder.AddMultipleAttributes(1, this.AdditionalAttributes);
        builder.AddAttribute(2, "class", $"form-select {this.CssClass}".Trim());
        builder.AddAttribute(3, "value", BindConverter.FormatValue(this.CurrentValueAsString));
        builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        foreach (var value in Enum.GetValues<TEnum>())
        {
            builder.OpenRegion(5);
            builder.OpenElement(6, "option");
            builder.AddAttribute(7, "value", value.ToString());
            builder.AddContent(8, value.ToString());
            builder.CloseElement();
            builder.CloseRegion();
        }

        builder.CloseElement();
    }
}
