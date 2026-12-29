// <copyright file="AdminLoginWorkflow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using System.Security.Cryptography;
using HNMO.Persistence.AdminAuth;

/// <summary>Evaluates login, lockout, remote-MFA, and trusted-browser rules (§4.1).</summary>
public sealed class AdminLoginWorkflow(
    AdminLoginService loginService,
    TimeProvider? time = null,
    AdminLoginFailureTracker? failureTracker = null)
{
    /// <summary>Number of consecutive failed password attempts before lockout.</summary>
    public const int MaxFailedAttempts = 5;

    /// <summary>Duration of account lockout after <see cref="MaxFailedAttempts"/> failures.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly AdminLoginFailureTracker _failureTracker = failureTracker ?? new AdminLoginFailureTracker();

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

    /// <summary>Generates single-use recovery codes and their BCrypt-encoded hash string matching <see cref="VerifyTwoFactor"/>.</summary>
    /// <param name="count">Number of recovery codes to generate.</param>
    /// <returns>The plaintext codes to display once and the semicolon-delimited BCrypt hash string to persist.</returns>
    public static (IReadOnlyList<string> Codes, string EncodedHashes) GenerateRecoveryCodes(int count = 8)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var codes = Enumerable.Range(0, count)
            .Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant())
            .ToList();
        var hashes = codes.Select(BCryptPasswordHasher.HashPassword);
        return (codes, string.Join(';', hashes));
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

    /// <summary>Evaluates password sign-in for <paramref name="user"/> using the shared <see cref="AdminLoginFailureTracker"/>.</summary>
    /// <param name="user">The resolved user, or <c>null</c> if not found.</param>
    /// <param name="password">The presented plaintext password.</param>
    /// <param name="fromAfar">Whether the request arrived from a remote/website-prefixed origin.</param>
    /// <param name="hasTrustedBrowserCookie">Whether a valid trusted-browser cookie was presented.</param>
    /// <param name="isPersistent">Whether the session should persist.</param>
    /// <returns>The login result.</returns>
    public LoginResult CheckPassword(
        AdminUser? user,
        string password,
        bool fromAfar,
        bool hasTrustedBrowserCookie,
        bool isPersistent)
    {
        var key = user?.NormalizedLoginName ?? user?.LoginName ?? string.Empty;
        var failures = this._failureTracker.GetFailures(key);
        var result = this.CheckPassword(user, password, fromAfar, hasTrustedBrowserCookie, isPersistent, ref failures);
        if (key.Length > 0)
        {
            this._failureTracker.SetFailures(key, failures);
        }

        return result;
    }

    /// <summary>Verifies a TOTP or single-use recovery code and issues an MFA session ticket on success.</summary>
    /// <param name="user">The authenticated user awaiting MFA verification.</param>
    /// <param name="code">The presented TOTP or recovery code.</param>
    /// <param name="secretProtector">The Data Protection helper for decrypting <see cref="AdminUser.ProtectedAuthenticatorKey"/>.</param>
    /// <param name="isPersistent">Whether the session should persist.</param>
    /// <param name="userStateChanged">Indicates whether <paramref name="user"/> was mutated and must be saved.</param>
    /// <returns>The login result.</returns>
    public LoginResult VerifyTwoFactor(
        AdminUser? user,
        string? code,
        AdminUserSecretProtector? secretProtector,
        bool isPersistent,
        out bool userStateChanged)
    {
        userStateChanged = false;
        if (user is null || user.IsDisabled || !user.IsTwoFactorEnabled)
        {
            return new LoginResult(LoginState.Failed);
        }

        var now = this._time.GetUtcNow();
        if (user.LockoutEnd is { } lockoutEnd && lockoutEnd > now)
        {
            return new LoginResult(LoginState.LockedOut);
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return new LoginResult(LoginState.TwoFactorRequired);
        }

        var mfaKey = GetTwoFactorFailureKey(user);
        var verified = TryVerifySecondFactorCode(user, code, secretProtector, now, out userStateChanged);
        if (!verified)
        {
            return this.RecordTwoFactorFailure(user, mfaKey, now, ref userStateChanged);
        }

        this._failureTracker.SetFailures(mfaKey, 0);
        loginService.PendingTwoFactorLoginName = null;
        var mfaClaims = AdminLoginService.CreateClaims(user, "pwd", "mfa");
        return new LoginResult(LoginState.Succeeded, loginService.IssueSessionTicket(mfaClaims, isPersistent));
    }

    /// <summary>Verifies the current password or current 2FA/recovery code before replacing an existing 2FA enrollment.</summary>
    /// <param name="user">The signed-in admin user.</param>
    /// <param name="currentPassword">The supplied current password, if any.</param>
    /// <param name="currentTwoFactorCode">The supplied current TOTP or recovery code, if any.</param>
    /// <param name="secretProtector">The protector for decrypting <see cref="AdminUser.ProtectedAuthenticatorKey"/>.</param>
    /// <param name="userStateChanged">Indicates whether <paramref name="user"/> was mutated and must be saved.</param>
    /// <param name="lockedOut">Indicates whether the account is currently locked out.</param>
    /// <returns><c>true</c> if re-authentication succeeded.</returns>
    public bool VerifyReauthentication(
        AdminUser? user,
        string? currentPassword,
        string? currentTwoFactorCode,
        AdminUserSecretProtector? secretProtector,
        out bool userStateChanged,
        out bool lockedOut)
    {
        userStateChanged = false;
        lockedOut = false;
        if (user is null || user.IsDisabled)
        {
            return false;
        }

        var now = this._time.GetUtcNow();
        if (user.LockoutEnd is { } lockoutEnd && lockoutEnd > now)
        {
            lockedOut = true;
            return false;
        }

        var mfaKey = GetTwoFactorFailureKey(user);
        if (!string.IsNullOrEmpty(currentPassword) && BCryptPasswordHasher.VerifyHashedPassword(currentPassword, user.PasswordHash))
        {
            this._failureTracker.SetFailures(mfaKey, 0);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(currentTwoFactorCode)
            && TryVerifySecondFactorCode(user, currentTwoFactorCode, secretProtector, now, out userStateChanged))
        {
            this._failureTracker.SetFailures(mfaKey, 0);
            return true;
        }

        var failed = this.RecordTwoFactorFailure(user, mfaKey, now, ref userStateChanged);
        lockedOut = failed.State == LoginState.LockedOut;
        return false;
    }

    private static string GetTwoFactorFailureKey(AdminUser user)
        => $"MFA:{user.NormalizedLoginName ?? user.LoginName}";

    private static bool TryVerifySecondFactorCode(
        AdminUser user,
        string code,
        AdminUserSecretProtector? secretProtector,
        DateTimeOffset now,
        out bool userStateChanged)
    {
        userStateChanged = false;
        var verified = false;
        if (!string.IsNullOrWhiteSpace(user.ProtectedAuthenticatorKey) && secretProtector is not null)
        {
            try
            {
                var sharedKey = secretProtector.Unprotect(user.ProtectedAuthenticatorKey);
                if (AuthenticatorSetupService.VerifyTotpCode(sharedKey, code, now, out var matchedStep)
                    && (user.LastAcceptedTotpStep is not { } lastStep || matchedStep > lastStep))
                {
                    user.LastAcceptedTotpStep = matchedStep;
                    userStateChanged = true;
                    verified = true;
                }
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                verified = false;
            }
        }

        if (!verified && TryConsumeRecoveryCode(user, code))
        {
            userStateChanged = true;
            verified = true;
        }

        return verified;
    }

    private static bool TryConsumeRecoveryCode(AdminUser user, string code)
    {
        if (string.IsNullOrWhiteSpace(user.RecoveryCodeHashes))
        {
            return false;
        }

        var candidate = code.Trim();
        var hashes = user.RecoveryCodeHashes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var matchedIndex = hashes.FindIndex(hash => BCryptPasswordHasher.VerifyHashedPassword(candidate, hash));
        if (matchedIndex < 0)
        {
            return false;
        }

        hashes.RemoveAt(matchedIndex);
        user.RecoveryCodeHashes = hashes.Count == 0 ? null : string.Join(';', hashes);
        return true;
    }

    private LoginResult RecordTwoFactorFailure(AdminUser user, string mfaKey, DateTimeOffset now, ref bool userStateChanged)
    {
        var failures = this._failureTracker.GetFailures(mfaKey) + 1;
        if (failures >= MaxFailedAttempts)
        {
            user.LockoutEnd = now + LockoutDuration;
            this._failureTracker.SetFailures(mfaKey, 0);
            userStateChanged = true;
            return new LoginResult(LoginState.LockedOut);
        }

        this._failureTracker.SetFailures(mfaKey, failures);
        return new LoginResult(LoginState.TwoFactorRequired);
    }

    /// <summary>Result of evaluating a password sign-in attempt.</summary>
    /// <param name="State">The resulting state.</param>
    /// <param name="Ticket">The single-use sign-in ticket when <see cref="LoginState.Succeeded"/>.</param>
    public sealed record LoginResult(LoginState State, string? Ticket = null);
}
