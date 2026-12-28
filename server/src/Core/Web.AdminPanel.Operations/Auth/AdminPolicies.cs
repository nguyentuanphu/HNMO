// <copyright file="AdminPolicies.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>Authorization policy names for the Admin Panel, REST API, and MCP endpoint.</summary>
internal static class AdminPolicies
{
    /// <summary>MCP endpoint access policy.</summary>
    public const string McpAccess = "HNMO.McpAccess";

    /// <summary>Viewer policy.</summary>
    public const string Viewer = "HNMO.Viewer";

    /// <summary>Operator policy.</summary>
    public const string Operator = "HNMO.Operator";

    /// <summary>Administrator policy.</summary>
    public const string Administrator = "HNMO.Administrator";

    /// <summary>CashShop policy.</summary>
    public const string CashShop = "HNMO.CashShop";

    /// <summary>Authenticated Operator policy.</summary>
    public const string AuthenticatedOperator = "Admin.AuthenticatedOperator";

    /// <summary>Authenticated CashShop policy.</summary>
    public const string AuthenticatedCashShop = "Admin.AuthenticatedCashShop";

    /// <summary>API-key Viewer policy.</summary>
    public const string ApiKeyViewer = "HNMO.ApiKeyViewer";
}
