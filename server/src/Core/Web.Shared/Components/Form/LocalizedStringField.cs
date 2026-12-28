// <copyright file="LocalizedStringField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Edits <see cref="LocalizedString"/> for <c>en</c> and <c>vi</c> only under R0 (§2.1.3).</summary>
public class LocalizedStringField : NotifyableInputBase<LocalizedString>
{
    private static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi");

    /// <summary>Validates that <paramref name="text"/> does not contain <see cref="LocalizedString.Separator"/>.</summary>
    /// <param name="text">The candidate translation string.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValidSegment(string? text)
        => string.IsNullOrEmpty(text) || !text.Contains(LocalizedString.Separator, StringComparison.Ordinal);

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var en = this.CurrentValue.GetTranslation(EnCulture) ?? string.Empty;
        var vi = this.CurrentValue.GetTranslation(ViCulture) ?? string.Empty;

        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "hnmo-localized-string");

        builder.OpenElement(2, "input");
        builder.AddAttribute(3, "type", "text");
        builder.AddAttribute(4, "placeholder", "en");
        builder.AddAttribute(5, "class", "form-control");
        builder.AddAttribute(6, "value", en);
        builder.AddAttribute(7, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.UpdateLocale(EnCulture, v), en));
        builder.CloseElement();

        builder.OpenElement(8, "input");
        builder.AddAttribute(9, "type", "text");
        builder.AddAttribute(10, "placeholder", "vi");
        builder.AddAttribute(11, "class", "form-control");
        builder.AddAttribute(12, "value", vi);
        builder.AddAttribute(13, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.UpdateLocale(ViCulture, v), vi));
        builder.CloseElement();

        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out LocalizedString result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = value ?? string.Empty;
        validationErrorMessage = null;
        return true;
    }

    private void UpdateLocale(CultureInfo culture, string? value)
    {
        if (!IsValidSegment(value))
        {
            return;
        }

        this.CurrentValue = this.CurrentValue.WithTranslation(culture, value ?? string.Empty);
    }
}
