// <copyright file="ActivityLogAdminCaller.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Caller identity and language context for administrator activity log operations.</summary>
/// <param name="IsAuthenticated">Whether the caller is authenticated.</param>
/// <param name="IsAdministrator">Whether the caller holds administrator rights.</param>
/// <param name="Name">Caller display or account name.</param>
/// <param name="Vietnamese">Whether responses should be formatted in Vietnamese instead of English.</param>
public sealed record ActivityLogAdminCaller(bool IsAuthenticated, bool IsAdministrator, string Name, bool Vietnamese = false)
{
    /// <summary>Creates an anonymous (unauthenticated) caller.</summary>
    /// <param name="vietnamese">Whether to localize errors in Vietnamese.</param>
    /// <returns>The anonymous caller.</returns>
    public static ActivityLogAdminCaller Anonymous(bool vietnamese = false) => new(false, false, string.Empty, vietnamese);

    /// <summary>Creates an authenticated non-administrator player caller.</summary>
    /// <param name="name">The player name.</param>
    /// <param name="vietnamese">Whether to localize errors in Vietnamese.</param>
    /// <returns>The player caller.</returns>
    public static ActivityLogAdminCaller Player(string name, bool vietnamese = false) => new(true, false, name, vietnamese);

    /// <summary>Creates an authenticated administrator caller.</summary>
    /// <param name="name">The administrator name.</param>
    /// <param name="vietnamese">Whether to localize responses in Vietnamese.</param>
    /// <returns>The administrator caller.</returns>
    public static ActivityLogAdminCaller Admin(string name, bool vietnamese = false) => new(true, true, name, vietnamese);
}
