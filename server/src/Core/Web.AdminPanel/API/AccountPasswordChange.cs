// <copyright file="AccountPasswordChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.ComponentModel.DataAnnotations;
using HNMO.Persistence;

/// <summary>DTO for resetting an account password (§3).</summary>
public sealed class AccountPasswordChange
{
    /// <summary>Gets or sets the new plaintext password (3..20 printable ASCII characters, no spaces or control characters).</summary>
    [Required]
    [StringLength(AccountPasswordRules.MaximumLength, MinimumLength = AccountPasswordRules.MinimumLength)]
    [RegularExpression(AccountPasswordRules.PrintableAsciiPattern, ErrorMessage = AccountPasswordRules.ValidationErrorMessage)]
    public string NewPassword { get; set; } = string.Empty;
}
