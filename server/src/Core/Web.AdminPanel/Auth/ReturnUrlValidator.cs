// <copyright file="ReturnUrlValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>Validates local redirect targets to prevent open redirects.</summary>
public static class ReturnUrlValidator
{
    /// <summary>Normalizes <paramref name="returnUrl"/> to a safe local path or <c>"/"</c>.</summary>
    /// <param name="returnUrl">The candidate return URL.</param>
    /// <returns>A safe local path.</returns>
    public static string NormalizeLocalUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return "/";
        }

        var trimmed = returnUrl.Trim();
        if (!trimmed.StartsWith('/') || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("/\\", StringComparison.Ordinal))
        {
            return "/";
        }

        if (trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return "/";
        }

        return trimmed;
    }
}
