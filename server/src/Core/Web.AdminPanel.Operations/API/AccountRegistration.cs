// <copyright file="AccountRegistration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.ComponentModel.DataAnnotations;
using HNMO.Persistence;

/// <summary>Account creation payload with ASCII alphanumeric login-name validation (§1.3).</summary>
public sealed class AccountRegistration
{
    /// <summary>Gets or sets the login name (3..10 ASCII alphanumeric characters).</summary>
    [Required]
    [RegularExpression("^[A-Za-z0-9]{3,10}$", ErrorMessage = "Login name must be 3 to 10 ASCII letters or digits.")]
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the email address.</summary>
    [Required]
    [EmailAddress]
    public string EMail { get; set; } = string.Empty;

    /// <summary>Gets or sets the plaintext password (3..20 printable ASCII characters, no spaces or control characters).</summary>
    [Required]
    [StringLength(AccountPasswordRules.MaximumLength, MinimumLength = AccountPasswordRules.MinimumLength)]
    [RegularExpression(AccountPasswordRules.PrintableAsciiPattern, ErrorMessage = AccountPasswordRules.ValidationErrorMessage)]
    public string Password { get; set; } = string.Empty;
}
