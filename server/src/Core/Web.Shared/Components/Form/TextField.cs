// <copyright file="TextField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using HNMO.Core.PlugIns;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Text, password (<c>[Secret]</c>), and multiline (<c>[DataType(MultilineText)]</c>) field (§2.1.3).</summary>
public class TextField : NotifyableInputBase<string>
{
    /// <summary>Gets a value indicating whether the bound property is marked with <see cref="SecretAttribute"/>.</summary>
    public bool IsSecret => this.GetPropertyAttribute<SecretAttribute>() is not null;

    /// <summary>Gets a value indicating whether the bound property is multiline text.</summary>
    public bool IsMultiline => this.GetPropertyAttribute<DataTypeAttribute>()?.DataType == DataType.MultilineText;

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (this.IsMultiline)
        {
            builder.OpenElement(0, "textarea");
            builder.AddAttribute(1, "rows", 5);
            builder.AddAttribute(2, "class", $"form-control {this.CssClass}");
            builder.AddAttribute(3, "value", BindConverter.FormatValue(this.CurrentValue));
            builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
            builder.CloseElement();
            return;
        }

        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", this.IsSecret ? "password" : "text");
        builder.AddAttribute(2, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(3, "value", BindConverter.FormatValue(this.CurrentValue));
        builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out string result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = value ?? string.Empty;
        validationErrorMessage = null;
        return true;
    }

    private TAttr? GetPropertyAttribute<TAttr>()
        where TAttr : Attribute
        => this.FieldIdentifier.Model?.GetType().GetProperty(this.FieldIdentifier.FieldName)?.GetCustomAttribute<TAttr>(inherit: true);
}
