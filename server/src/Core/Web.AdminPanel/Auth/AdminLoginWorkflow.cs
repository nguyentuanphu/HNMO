// <copyright file="AdminLoginWorkflow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using HNMO.Persistence.AdminAuth;

/// <summary>Evaluates login, lockout, remote-MFA, and trusted-browser rules (§4.1).</summary>
public sealed class AdminLoginWorkflow(
    AdminLoginService loginService,
    TimeProvider? time = null)
{
    /// <summary>Number of consecutive failed password attempts before lockout.</summary>
    public const int MaxFailedAttempts = 5;

    /// <summary>Duration of account lockout after <see cref="MaxFailedAttempts"/> failures.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Outcome states of <see cref="AdminLoginWorkflow"/> (§4.1).</summary>
    public enum LoginState
    {
        /// <summary>Initial state.</summary>
        Anonymous,

        /// <summary>Password verified.</summary>
        PasswordChecked,

        /// <summary>Unknown user, disabled user, or invalid password.</summary>
        Failed,

        /// <summary>Account is temporarily locked out.</summary>
        LockedOut,

        /// <summary>Remote login requires 2FA enrollment on the host computer first.</summary>
        TwoFactorSetupRequired,

        /// <summary>TOTP or recovery code verification is required.</summary>
        TwoFactorRequired,

        /// <summary>Login succeeded and a single-use ticket was issued.</summary>
        Succeeded,
    }

    /// <summary>Evaluates password sign-in for <paramref name="user"/> (§4.1).</summary>
    /// <param name="user">The resolved user, or <c>null</c> if not found.</param>
    /// <param name="password">The presented plaintext password.</param>
    /// <param name="fromAfar">Whether the request arrived from a remote/website-prefixed origin.</param>
    /// <param name="hasTrustedBrowserCookie">Whether a valid trusted-browser cookie was presented.</param>
    /// <param name="isPersistent">Whether the session should persist.</param>
    /// <param name="failedAttempts">Current failed attempt counter for this user (incremented on wrong password).</param>
    /// <returns>The login result.</returns>
    public LoginResult CheckPassword(
        AdminUser? user,
        string password,
        bool fromAfar,
        bool hasTrustedBrowserCookie,
        bool isPersistent,
        ref int failedAttempts)
    {
        if (user is null || user.IsDisabled)
        {
            return new LoginResult(LoginState.Failed);
        }

        var now = this._time.GetUtcNow();
        if (user.LockoutEnd is { } lockoutEnd && lockoutEnd > now)
        {
            return new LoginResult(LoginState.LockedOut);
        }

        if (!BCryptPasswordHasher.VerifyHashedPassword(password, user.PasswordHash))
        {
            failedAttempts++;
            if (failedAttempts >= MaxFailedAttempts)
            {
                user.LockoutEnd = now + LockoutDuration;
                failedAttempts = 0;
                return new LoginResult(LoginState.LockedOut);
            }

            return new LoginResult(LoginState.Failed);
        }

        failedAttempts = 0;
        user.LockoutEnd = null;

        if (user.IsTwoFactorEnabled)
        {
            if (hasTrustedBrowserCookie)
            {
                var mfaClaims = AdminLoginService.CreateClaims(user, "pwd", "mfa");
                return new LoginResult(LoginState.Succeeded, loginService.IssueSessionTicket(mfaClaims, isPersistent));
            }

            loginService.PendingTwoFactorLoginName = user.LoginName;
            return new LoginResult(LoginState.TwoFactorRequired);
        }

        if (fromAfar)
        {
            return new LoginResult(LoginState.TwoFactorSetupRequired);
        }

        var claims = AdminLoginService.CreateClaims(user, "pwd");
        return new LoginResult(LoginState.Succeeded, loginService.IssueSessionTicket(claims, isPersistent));
    }

    /// <summary>Result of evaluating a password sign-in attempt.</summary>
    /// <param name="State">The resulting state.</param>
    /// <param name="Ticket">The single-use sign-in ticket when <see cref="LoginState.Succeeded"/>.</param>
    public sealed record LoginResult(LoginState State, string? Ticket = null);
}
