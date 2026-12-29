// <copyright file="AccountPasswordRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Validation rules for account passwords.</summary>
public static class AccountPasswordRules
{
    /// <summary>Minimum allowed password length.</summary>
    public const int MinimumLength = 3;

    /// <summary>Maximum allowed password length.</summary>
    public const int MaximumLength = 20;

    /// <summary>Regular expression matching 3 to 20 printable ASCII characters without spaces or control characters (<c>0x21–0x7E</c>).</summary>
    public const string PrintableAsciiPattern = @"^[\x21-\x7E]{3,20}$";

    /// <summary>Error message returned when a password does not satisfy <see cref="PrintableAsciiPattern"/>.</summary>
    public const string ValidationErrorMessage = "Password must be 3 to 20 printable ASCII characters without spaces or control characters.";

    /// <summary>Determines whether <paramref name="password"/> consists of 3 to 20 printable ASCII characters (<c>0x21–0x7E</c>).</summary>
    /// <param name="password">The candidate password.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool IsValid(string? password)
    {
        if (password is null || password.Length < MinimumLength || password.Length > MaximumLength)
        {
            return false;
        }

        foreach (var ch in password)
        {
            if (ch < 0x21 || ch > 0x7E)
            {
                return false;
            }
        }

        return true;
    }
}
