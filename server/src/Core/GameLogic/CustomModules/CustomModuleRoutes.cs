// <copyright file="CustomModuleRoutes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Provisional route constants for custom module client slices and host-only reloads (ready to fold into <c>HnmoWebRoutes</c>).</summary>
public static class CustomModuleRoutes
{
    /// <summary>Read-only endpoint returning the sanitized client slice for a realm.</summary>
    public const string ClientSlice = "/api/custom-modules/client-slice";

    /// <summary>Host-only endpoint triggering atomic reload of signed custom module bundles.</summary>
    public const string HostReload = "/admin/custom-modules/reload";
}
