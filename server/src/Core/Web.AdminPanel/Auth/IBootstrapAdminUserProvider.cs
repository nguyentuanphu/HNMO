// <copyright file="IBootstrapAdminUserProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using HNMO.Persistence.AdminAuth;

/// <summary>Abstraction for the non-DB emergency bootstrap administrator user (§2.4, §2.6).</summary>
public interface IBootstrapAdminUserProvider
{
    /// <summary>Gets the active bootstrap administrator user, or <c>null</c> if unconfigured.</summary>
    AdminUser? User { get; }

    /// <summary>Atomically advances the accepted TOTP step to prevent replay.</summary>
    /// <param name="step">The candidate TOTP time step.</param>
    /// <returns><c>true</c> if <paramref name="step"/> is strictly newer than the previous step.</returns>
    bool TryAdvanceTotpStep(long step);
}
