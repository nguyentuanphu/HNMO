// <copyright file="PasswordHashField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Password hash input field enforcing length 3..20 (§2.1.3).</summary>
public class PasswordHashField : NotifyableInputBase<string>
{
    /// <summary>Minimum accepted plaintext password length.</summary>
    public const int MinLength = 3;

    /// <summary>Maximum accepted plaintext password length.</summary>
    public const int MaxLength = 20;

    /// <summary>Gets or sets an optional hash transform applied to valid plaintext inputs.</summary>
    [Parameter]
    public Func<string, string>? Hasher { get; set; }

    /// <summary>Validates plaintext password length (3..20 characters).</summary>
    /// <param name="plaintext">The candidate plaintext password.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValidLength(string? plaintext)
        => !string.IsNullOrEmpty(plaintext) && plaintext.Length is >= MinLength and <= MaxLength;

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "password");
        builder.AddAttribute(2, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(3, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, string.Empty));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out string result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (!IsValidLength(value))
        {
            result = string.Empty;
            validationErrorMessage = $"Password must be between {MinLength} and {MaxLength} characters.";
            return false;
        }

        result = this.Hasher is not null ? this.Hasher(value!) : value!;
        validationErrorMessage = null;
        return true;
    }
}
