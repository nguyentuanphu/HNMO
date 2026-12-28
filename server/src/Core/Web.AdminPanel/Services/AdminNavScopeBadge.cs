// <copyright file="AdminNavScopeBadge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

/// <summary>Formats EN/VI realm scope badges for <c>s6</c>, <c>s9</c>, <c>arena</c>, and <c>classic</c> (§5.6).</summary>
public static class AdminNavScopeBadge
{
    /// <summary>Returns the localized scope badge label for <paramref name="seasonKey"/>.</summary>
    /// <param name="seasonKey">The realm key.</param>
    /// <param name="culture">Optional UI culture.</param>
    /// <returns>The localized badge text.</returns>
    public static string GetLabel(string seasonKey, CultureInfo? culture = null)
    {
        var isVi = string.Equals((culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        return seasonKey.ToLowerInvariant() switch
        {
            "s6" => isVi ? "Chỉ Season 6.3" : "Season 6.3 only",
            "s9" => isVi ? "Chỉ Season 9" : "Season 9 only",
            "arena" => isVi ? "Chỉ Đấu trường" : "Arena only",
            "classic" => isVi ? "Chỉ Cổ điển 0.97d" : "Classic 0.97d only",
            _ => seasonKey,
        };
    }
}
