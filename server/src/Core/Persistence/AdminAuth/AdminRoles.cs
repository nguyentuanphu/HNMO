// <copyright file="AdminRoles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>Rules for the roles of administrators.</summary>
public static class AdminRoles
{
    /// <summary>The role for the cash shop, which stands beside the others.</summary>
    public const string CashShop = "CashShop";

    /// <summary>The identifier of the user for the first setup, which isn't stored.</summary>
    public static readonly Guid BootstrapUserId = new("00000000-0000-0000-0000-00000000B007");

    /// <summary>Gets all roles which a role includes, the lowest one first.</summary>
    /// <param name="role">The name of one role. Only the letters of <see cref="CashShop"/> can be upper or lower case.</param>
    /// <returns>The names of the roles. Empty, if the role isn't known.</returns>
    /// <remarks>Unconfirmed: the order, and that the number of a role, several roles or spaces aren't a name.</remarks>
    public static IReadOnlyList<string> GetEffectiveRoles(string role)
    {
        if (string.Equals(role, CashShop, StringComparison.OrdinalIgnoreCase))
        {
            return [CashShop];
        }

        var names = Enum.GetNames<AdminRole>();
        var included = names.Take(Array.IndexOf(names, role) + 1);
        return role == nameof(AdminRole.Administrator) ? [.. included, CashShop] : [.. included];
    }

    /// <summary>Determines whether one of the roles is the one of an administrator.</summary>
    /// <param name="roles">The names of the roles, separated by commas.</param>
    /// <returns><c>true</c>, if it's there.</returns>
    /// <remarks>Unconfirmed: the spec has only the name. The names are compared like in <see cref="GetEffectiveRoles"/>.</remarks>
    public static bool HasAdministrator(string? roles)
        => roles?.Split(',', StringSplitOptions.TrimEntries).Contains(nameof(AdminRole.Administrator)) is true;
}
