// <copyright file="AdminUserSecretProtector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using Microsoft.AspNetCore.DataProtection;

/// <summary>Protects stored TOTP secrets using Data Protection (§2.4).</summary>
public sealed class AdminUserSecretProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector(AdminAuthenticationDefaults.AdminUserSecretsPurpose);

    /// <summary>Encrypts <paramref name="plaintextSecret"/>.</summary>
    /// <param name="plaintextSecret">The base32 TOTP secret.</param>
    /// <returns>The protected payload.</returns>
    public string Protect(string plaintextSecret) => this._protector.Protect(plaintextSecret);

    /// <summary>Decrypts <paramref name="protectedSecret"/>.</summary>
    /// <param name="protectedSecret">The protected payload.</param>
    /// <returns>The plaintext TOTP secret.</returns>
    public string Unprotect(string protectedSecret) => this._protector.Unprotect(protectedSecret);
}
