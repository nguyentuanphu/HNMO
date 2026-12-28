// <copyright file="AccountService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.DataModel.Entities;

/// <summary>Shared account query and validation helpers (§1.1.1).</summary>
public sealed class AccountService
{
    /// <summary>Validates login name and password bounds for new accounts.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The plaintext password.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool ValidateCreation(string? loginName, string? password)
        => !string.IsNullOrWhiteSpace(loginName)
           && loginName.Trim().Length is >= 3 and <= 10
           && !string.IsNullOrEmpty(password)
           && password.Length is >= 3 and <= 20;

    /// <summary>Filters accounts by login name or email substring.</summary>
    /// <param name="accounts">The source accounts.</param>
    /// <param name="query">Optional search query.</param>
    /// <returns>The matching accounts.</returns>
    public static IReadOnlyList<Account> Filter(IEnumerable<Account> accounts, string? query)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        if (string.IsNullOrWhiteSpace(query))
        {
            return accounts.ToList();
        }

        var term = query.Trim();
        return accounts
            .Where(a => a.LoginName.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || a.EMail.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}
