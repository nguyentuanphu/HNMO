// <copyright file="BootstrapAdminUserProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Provides the non-DB emergency bootstrap administrator user (§2.4, §2.6).</summary>
public sealed class BootstrapAdminUserProvider : IBootstrapAdminUserProvider
{
    /// <summary>Fixed identifier of the emergency bootstrap administrator.</summary>
    public static readonly Guid BootstrapUserId = new("00000000-0000-0000-0000-00000000B007");

    private readonly Lock _totpSync = new();
    private long _lastTotpStep = -1;

    /// <summary>Initializes a new instance of the <see cref="BootstrapAdminUserProvider"/> class.</summary>
    /// <param name="secretProtector">The secret protector for optional env-var TOTP secrets.</param>
    /// <param name="configuredUser">Optional configured username.</param>
    /// <param name="configuredPasswordHash">Optional configured BCrypt hash.</param>
    public BootstrapAdminUserProvider(
        AdminUserSecretProtector? secretProtector = null,
        string? configuredUser = null,
        string? configuredPasswordHash = null)
    {
        var envUser = Environment.GetEnvironmentVariable("HNMO_ADMIN_USER");
        var envPass = Environment.GetEnvironmentVariable("HNMO_ADMIN_PASSWORD");
        var envTotp = Environment.GetEnvironmentVariable("HNMO_ADMIN_TOTP_SECRET");

        string? loginName = null;
        string? passwordHash = null;
        string? protectedTotp = null;
        var twoFactorEnabled = false;

        if (!string.IsNullOrWhiteSpace(envUser) && !string.IsNullOrWhiteSpace(envPass))
        {
            loginName = envUser.Trim();
            passwordHash = BCryptPasswordHasher.HashPassword(envPass);
            if (!string.IsNullOrWhiteSpace(envTotp) && secretProtector is not null)
            {
                var normalized = new string([.. envTotp.Where(c => !char.IsWhiteSpace(c))]).ToUpperInvariant();
                if (normalized.Length > 0)
                {
                    protectedTotp = secretProtector.Protect(normalized);
                    twoFactorEnabled = true;
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(configuredUser) && !string.IsNullOrWhiteSpace(configuredPasswordHash))
        {
            loginName = configuredUser.Trim();
            passwordHash = configuredPasswordHash;
        }

        if (loginName is not null && passwordHash is not null)
        {
            this.User = new AdminUser
            {
                Id = BootstrapUserId,
                LoginName = loginName,
                NormalizedLoginName = loginName.ToUpperInvariant(),
                PasswordHash = passwordHash,
                Role = nameof(AdminRole.Administrator),
                SecurityStamp = Guid.NewGuid().ToString("N"),
                IsTwoFactorEnabled = twoFactorEnabled,
                ProtectedAuthenticatorKey = protectedTotp,
            };
        }
    }

    /// <summary>Gets the active bootstrap administrator user, or <c>null</c> if unconfigured.</summary>
    public AdminUser? User { get; }

    /// <summary>Returns whether <paramref name="userId"/> is the bootstrap administrator.</summary>
    /// <param name="userId">The user ID.</param>
    /// <returns><c>true</c> if bootstrap user.</returns>
    public static bool IsBootstrapUser(Guid userId) => userId == BootstrapUserId;

    /// <summary>Atomically advances the accepted TOTP step to prevent replay.</summary>
    /// <param name="step">The candidate TOTP time step.</param>
    /// <returns><c>true</c> if <paramref name="step"/> is strictly newer than the previous step.</returns>
    public bool TryAdvanceTotpStep(long step)
    {
        lock (this._totpSync)
        {
            if (step <= this._lastTotpStep)
            {
                return false;
            }

            this._lastTotpStep = step;
            return true;
        }
    }
}
