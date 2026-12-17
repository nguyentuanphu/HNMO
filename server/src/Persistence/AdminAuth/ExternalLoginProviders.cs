// <copyright file="ExternalLoginProviders.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>
/// Supported external identity providers for <see cref="AdminUserExternalLogin"/>.
/// </summary>
public static class ExternalLoginProviders
{
    /// <summary>
    /// The Google OIDC / Hub-relayed identity provider identifier.
    /// </summary>
    public const string Google = "google";
}
