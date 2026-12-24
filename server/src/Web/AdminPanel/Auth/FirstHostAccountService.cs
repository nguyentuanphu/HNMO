// <copyright file="FirstHostAccountService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The result of creating the first host account or of resetting its password.
/// </summary>
public enum HostAccountStatus
{
    /// <summary>The account was created or the password changed.</summary>
    Done,

    /// <summary>An admin user exists already (creation) or none exists (reset).</summary>
    NotAllowed,

    /// <summary>The database isn't ready yet; try again in a moment.</summary>
    DatabaseNotReady,

    /// <summary>The name is missing, too short or has odd characters.</summary>
    InvalidName,

    /// <summary>The e-mail address isn't an address.</summary>
    InvalidEmail,

    /// <summary>The password is shorter than 12 characters or too long.</summary>
    WeakPassword,

    /// <summary>The password and its confirmation differ.</summary>
    PasswordsDiffer,

    /// <summary>Too many tries; wait a minute.</summary>
    RateLimited,

    /// <summary>Something else went wrong; see the log.</summary>
    Failed,

    /// <summary>The acceptance of the host agreement couldn't be written, so no account was made.</summary>
    AgreementNotSaved,
}

/// <summary>
/// The result of creating the first host account.
/// </summary>
/// <param name="Status">How it went.</param>
/// <param name="WebsiteKey">
/// The plain text of the Administrator API key made for the player website, only when the account was created and the
/// key could be stored; <c>null</c> otherwise. It is returned once and never stored or logged in plain text.
/// </param>
public sealed record HostAccountCreation(HostAccountStatus Status, string? WebsiteKey = null);

/// <summary>
/// The result of creating the first passwordless host Administrator linked to a verified Google account.
/// </summary>
/// <param name="Status">How it went.</param>
/// <param name="User">The created Administrator user when <paramref name="Status"/> is <see cref="HostAccountStatus.Done"/>.</param>
/// <param name="WebsiteKey">The plain-text website API key generated once for <c>save/api-key.txt</c>, or <c>null</c>.</param>
public sealed record HostGoogleAccountCreation(HostAccountStatus Status, AdminUser? User = null, string? WebsiteKey = null);

/// <summary>
/// The state the host's control page needs to decide whether to show the first-account form.
/// </summary>
/// <param name="DatabaseReady">Whether the admin users can be read yet.</param>
/// <param name="NeedsFirstAccount">Whether no admin user exists, so the form is due.</param>
public sealed record HostAccountState(bool DatabaseReady, bool NeedsFirstAccount);

/// <summary>
/// Creates the first Administrator (the host's account) while none exists, and resets a lost password on the host
/// computer. The password is never logged. Callers decide who may call it (<see cref="HostSetupEndpoints"/>).
/// </summary>
public sealed class FirstHostAccountService
{
    /// <summary>The shortest password.</summary>
    public const int MinimumPasswordLength = 12;

    /// <summary>The longest password.</summary>
    public const int MaximumPasswordLength = 100;

    /// <summary>The name of the API key made together with the host account (the player website's connection).</summary>
    public const string WebsiteKeyName = "Website connection (created with the host account)";

    private const int AttemptsPerWindow = 8;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly IAdminUserRepository _users;
    private readonly IApiKeyRepository? _apiKeys;
    private readonly AdminUserAvailabilityService _availability;
    private readonly AdminPanelSetupMode _setupMode;
    private readonly ILogger<FirstHostAccountService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Queue<DateTime> _attempts = new();
    private readonly Func<DateTime> _clock;

    /// <summary>
    /// Initializes a new instance of the <see cref="FirstHostAccountService"/> class.
    /// </summary>
    /// <param name="scopes">The scope factory (the user manager is scoped).</param>
    /// <param name="users">The admin users.</param>
    /// <param name="availability">The "any user exists" answer shared by the panel.</param>
    /// <param name="setupMode">The setup mode of the panel.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="clock">The clock (tests).</param>
    /// <param name="apiKeys">The API keys; without it no website key is made.</param>
    public FirstHostAccountService(
        IServiceScopeFactory scopes,
        IAdminUserRepository users,
        AdminUserAvailabilityService availability,
        AdminPanelSetupMode setupMode,
        ILogger<FirstHostAccountService> logger,
        Func<DateTime>? clock = null,
        IApiKeyRepository? apiKeys = null)
    {
        this._scopes = scopes;
        this._users = users;
        this._apiKeys = apiKeys;
        this._availability = availability;
        this._setupMode = setupMode;
        this._logger = logger;
        this._clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>
    /// Checks the shape of an e-mail address: one "@", something on both sides, a dot in the domain, no spaces.
    /// Any address is accepted (no mail is sent to verify it).
    /// </summary>
    /// <param name="email">The address.</param>
    /// <returns>Whether it looks like an address.</returns>
    public static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254 || email.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return false;
        }

        var at = email.IndexOf('@', StringComparison.Ordinal);
        if (at < 1 || at != email.LastIndexOf('@') || at == email.Length - 1)
        {
            return false;
        }

        var domain = email[(at + 1)..];
        return domain.Contains('.', StringComparison.Ordinal) && !domain.StartsWith('.') && !domain.EndsWith('.');
    }

    /// <summary>
    /// Checks a login name: 3 to 100 characters without control characters or spaces at the ends.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>Whether it is acceptable.</returns>
    public static bool IsValidName(string? name)
        => name is { Length: >= 3 and <= 100 } && name.Trim() == name && !name.Any(char.IsControl);

    /// <summary>
    /// Gets whether the form is due: the database answers and no admin user exists.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state.</returns>
    public async Task<HostAccountState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        if (!await this._users.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return new HostAccountState(false, false);
        }

        return new HostAccountState(true, await this._setupMode.IsActiveAsync(cancellationToken).ConfigureAwait(false));
    }

    private readonly ConcurrentDictionary<string, (string LoginName, DateTimeOffset ExpiresAt)> _signInTokens = new(StringComparer.Ordinal);

    /// <summary>Creates a short-lived single-use sign-in token for the newly created host account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The token.</returns>
    public string CreateOneTimeSignInToken(string loginName)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        this._signInTokens[token] = (loginName.Trim(), DateTimeOffset.UtcNow.AddMinutes(3));
        return token;
    }

    /// <summary>Consumes a single-use sign-in token if valid and unexpired.</summary>
    /// <param name="token">The token.</param>
    /// <param name="loginName">The associated login name.</param>
    /// <returns><c>true</c> if valid and consumed.</returns>
    public bool TryConsumeOneTimeSignInToken(string? token, out string loginName)
    {
        loginName = string.Empty;
        if (string.IsNullOrWhiteSpace(token) || !this._signInTokens.TryRemove(token.Trim(), out var entry))
        {
            return false;
        }

        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return false;
        }

        loginName = entry.LoginName;
        return true;
    }

    /// <summary>
    /// Creates the first Administrator. Works once: only while no admin user exists.
    /// </summary>
    /// <param name="name">The login name.</param>
    /// <param name="email">The private e-mail address (only for password resets, never sent anywhere).</param>
    /// <param name="password">The password (12 or more characters).</param>
    /// <param name="confirmation">The password again.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    public async Task<HostAccountStatus> CreateFirstAsync(string? name, string? email, string? password, string? confirmation, CancellationToken cancellationToken = default)
        => (await this.CreateAsync(name, email, password, confirmation, withWebsiteKey: false, allowMissingEmail: false, cancellationToken).ConfigureAwait(false)).Status;

    /// <summary>
    /// Creates the first Administrator like <see cref="CreateFirstAsync"/> and, after it, one Administrator API key which the
    /// player website needs (registration and login). If the key can't be made the account still stands and no key is returned.
    /// </summary>
    /// <param name="name">The login name.</param>
    /// <param name="email">The private e-mail address.</param>
    /// <param name="password">The password.</param>
    /// <param name="confirmation">The password again.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result, with the key in plain text when one was made (shown once, only to the launcher).</returns>
    public Task<HostAccountCreation> CreateFirstWithWebsiteKeyAsync(string? name, string? email, string? password, string? confirmation, CancellationToken cancellationToken = default)
        => this.CreateAsync(name, email, password, confirmation, withWebsiteKey: true, allowMissingEmail: false, cancellationToken);

    /// <summary>
    /// Creates the first Administrator from the minimal loopback browser form where e-mail is omitted (collected later in the setup wizard).
    /// Non-empty e-mail values are still validated strictly.
    /// </summary>
    /// <param name="name">The login name.</param>
    /// <param name="email">Optional private e-mail address.</param>
    /// <param name="password">The password.</param>
    /// <param name="confirmation">The password again.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="agreement">
    /// Writes the acceptance of the host agreement: announced right before the account is made (else none is made) and
    /// confirmed right after.
    /// </param>
    /// <returns>The result with the one-time website API key when created.</returns>
    internal Task<HostAccountCreation> CreateFirstBrowserWithWebsiteKeyAsync(string? name, string? email, string? password, string? confirmation, CancellationToken cancellationToken = default, HostAgreementRecording? agreement = null)
        => this.CreateAsync(name, email, password, confirmation, withWebsiteKey: true, allowMissingEmail: true, cancellationToken, agreement);

    /// <summary>
    /// Derives a valid login name from a verified Google email address for passwordless first-host creation.
    /// </summary>
    /// <param name="verifiedEmail">The verified email address.</param>
    /// <returns>A sanitized login name passing <see cref="IsValidName"/>.</returns>
    public static string DeriveGoogleLoginName(string? verifiedEmail)
    {
        var raw = (verifiedEmail ?? string.Empty).Trim();
        var at = raw.IndexOf('@', StringComparison.Ordinal);
        var local = at > 0 ? raw[..at] : raw;
        var plus = local.IndexOf('+', StringComparison.Ordinal);
        if (plus > 0)
        {
            local = local[..plus];
        }

        var filtered = new string(local.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-').ToArray()).Trim('.', '-', '_');
        if (filtered.Length > 64)
        {
            filtered = filtered[..64].TrimEnd('.', '-', '_');
        }

        return IsValidName(filtered) ? filtered : "admin";
    }

    /// <summary>
    /// Creates the first passwordless Administrator account bound to a verified Google subject and creates the
    /// website connection API key. Rolls back the user record if external login binding fails.
    /// </summary>
    /// <param name="verifiedEmail">The verified email returned by the HNMO Hub OIDC relay.</param>
    /// <param name="providerSubject">The immutable verified Google subject.</param>
    /// <param name="externalLogins">The external login repository.</param>
    /// <param name="saveDir">The save directory holding <c>host-account-ready.json</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="agreement">Writes the acceptance of the host agreement, see <see cref="CreateFirstBrowserWithWebsiteKeyAsync"/>.</param>
    /// <returns>The creation outcome including the created user and one-time website API key.</returns>
    public async Task<HostGoogleAccountCreation> CreateFirstGoogleWithWebsiteKeyAsync(
        string? verifiedEmail,
        string? providerSubject,
        IAdminUserExternalLoginRepository externalLogins,
        string? saveDir,
        CancellationToken cancellationToken = default,
        HostAgreementRecording? agreement = null)
    {
        ArgumentNullException.ThrowIfNull(externalLogins);

        if (this.IsRateLimited())
        {
            return new(HostAccountStatus.RateLimited);
        }

        var email = verifiedEmail?.Trim();
        var subject = providerSubject?.Trim();
        if (!IsValidEmail(email))
        {
            return new(HostAccountStatus.InvalidEmail);
        }

        if (string.IsNullOrEmpty(subject))
        {
            return new(HostAccountStatus.Failed);
        }

        var loginName = DeriveGoogleLoginName(email);

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (HostAccountReadyMarker.IsReady(saveDir))
            {
                return new(HostAccountStatus.NotAllowed);
            }

            if (!await this._users.EnsureStorageAsync(cancellationToken).ConfigureAwait(false)
                || !await externalLogins.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
            {
                return new(HostAccountStatus.DatabaseNotReady);
            }

            // Re-checked inside the gate so concurrent Google and local setup requests cannot both succeed.
            if (!await this._setupMode.IsActiveAsync(cancellationToken).ConfigureAwait(false))
            {
                return new(HostAccountStatus.NotAllowed);
            }

            using var scope = this._scopes.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            var user = new AdminUser
            {
                LoginName = loginName,
                Email = email,
                PasswordHash = string.Empty,
                Roles = AdminRoles.Administrator,
            };

            if (await this.FindRefusalAsync(userManager, user, null).ConfigureAwait(false) is { } refusal)
            {
                return new(refusal);
            }

            if (agreement?.TryAnnounce(loginName) is false)
            {
                return new(HostAccountStatus.AgreementNotSaved);
            }

            var createResult = await userManager.CreateAsync(user).ConfigureAwait(false);
            if (!createResult.Succeeded)
            {
                this._logger.LogWarning("The first Google host account could not be created: {Errors}", string.Join(' ', createResult.Errors.Select(e => e.Code)));
                return new(HostAccountStatus.Failed);
            }

            AdminExternalLoginMutationResult bind;
            try
            {
                bind = await externalLogins.BindDirectAsync(
                    user.Id,
                    ExternalLoginProviders.Google,
                    subject,
                    email!,
                    user.Id,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await this.TryRollbackGoogleHostUserAsync(scope.ServiceProvider, userManager, user, "bind cancelled").ConfigureAwait(false);
                throw;
            }
            catch (Exception ex)
            {
                await this.TryRollbackGoogleHostUserAsync(scope.ServiceProvider, userManager, user, "bind threw exception").ConfigureAwait(false);
                this._logger.LogWarning(ex, "The first Google host account could not be bound due to an unexpected error.");
                return new(HostAccountStatus.Failed);
            }

            if (bind.Status != AdminExternalLoginMutationStatus.Succeeded)
            {
                await this.TryRollbackGoogleHostUserAsync(scope.ServiceProvider, userManager, user, $"bind returned {bind.Status}").ConfigureAwait(false);
                this._logger.LogWarning("The first Google host account could not be bound: {Status}", bind.Status);
                return new(HostAccountStatus.Failed);
            }

            agreement?.Confirm();
            this._availability.NotifyUserCreated();
            var disabledKeys = await this._setupMode.DisableApiKeysAsync(cancellationToken).ConfigureAwait(false);
            this._logger.LogInformation("The first passwordless Google host account '{LoginName}' was created ({DisabledKeys} API key(s) of the setup mode disabled).", user.LoginName, disabledKeys);
            var websiteKey = await this.TryCreateWebsiteKeyAsync(cancellationToken).ConfigureAwait(false);
            return new(HostAccountStatus.Done, user, websiteKey);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>
    /// Asks everything the user manager would refuse the account for (such as a space or an accent in the name) before
    /// anything is written.
    /// </summary>
    private async Task<HostAccountStatus?> FindRefusalAsync(UserManager<AdminUser> userManager, AdminUser user, string? password)
    {
        foreach (var validator in password is null ? [] : userManager.PasswordValidators)
        {
            if (!(await validator.ValidateAsync(userManager, user, password).ConfigureAwait(false)).Succeeded)
            {
                return HostAccountStatus.WeakPassword;
            }
        }

        foreach (var validator in userManager.UserValidators)
        {
            var result = await validator.ValidateAsync(userManager, user).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                this._logger.LogWarning("The first host account was refused: {Errors}", string.Join(' ', result.Errors.Select(e => e.Code)));
                return result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidUserName)) ? HostAccountStatus.InvalidName : HostAccountStatus.Failed;
            }
        }

        return null;
    }

    private async Task TryRollbackGoogleHostUserAsync(
        IServiceProvider services,
        UserManager<AdminUser> userManager,
        AdminUser user,
        string reason)
    {
        try
        {
            var userStore = services.GetService<IUserStore<AdminUser>>();
            var deleteResult = userStore is not null
                ? await userStore.DeleteAsync(user, CancellationToken.None).ConfigureAwait(false)
                : await userManager.DeleteAsync(user).ConfigureAwait(false);
            if (!deleteResult.Succeeded)
            {
                this._logger.LogError(
                    "Could not roll back first Google host user '{UserId}' ({Reason}): {Errors}",
                    user.Id,
                    reason,
                    string.Join(' ', deleteResult.Errors.Select(e => e.Code)));
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Could not roll back first Google host user '{UserId}' ({Reason}).", user.Id, reason);
        }
    }

    private async Task<HostAccountCreation> CreateAsync(string? name, string? email, string? password, string? confirmation, bool withWebsiteKey, bool allowMissingEmail, CancellationToken cancellationToken, HostAgreementRecording? agreement = null)
    {
        if (this.IsRateLimited())
        {
            return new(HostAccountStatus.RateLimited);
        }

        name = name?.Trim();
        email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        if (!IsValidName(name))
        {
            return new(HostAccountStatus.InvalidName);
        }

        if (!(allowMissingEmail && email is null) && !IsValidEmail(email))
        {
            return new(HostAccountStatus.InvalidEmail);
        }

        if (password is not { Length: >= MinimumPasswordLength and <= MaximumPasswordLength })
        {
            return new(HostAccountStatus.WeakPassword);
        }

        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            return new(HostAccountStatus.PasswordsDiffer);
        }

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await this._users.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
            {
                return new(HostAccountStatus.DatabaseNotReady);
            }

            // Re-checked inside the gate: two requests at once can't both create the first account.
            if (!await this._setupMode.IsActiveAsync(cancellationToken).ConfigureAwait(false))
            {
                return new(HostAccountStatus.NotAllowed);
            }

            using var scope = this._scopes.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            var user = new AdminUser { LoginName = name!, Email = email, Roles = AdminRoles.Administrator };
            if (await this.FindRefusalAsync(userManager, user, password).ConfigureAwait(false) is { } refusal)
            {
                return new(refusal);
            }

            if (agreement?.TryAnnounce(name!) is false)
            {
                return new(HostAccountStatus.AgreementNotSaved);
            }

            var result = await userManager.CreateAsync(user, password).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                this._logger.LogWarning("The first host account could not be created: {Errors}", string.Join(' ', result.Errors.Select(e => e.Code)));
                return new(HostAccountStatus.Failed);
            }

            agreement?.Confirm();
            this._availability.NotifyUserCreated();
            var disabledKeys = await this._setupMode.DisableApiKeysAsync(cancellationToken).ConfigureAwait(false);
            this._logger.LogInformation("The first host account '{LoginName}' was created ({DisabledKeys} API key(s) of the setup mode disabled).", name, disabledKeys);
            var websiteKey = withWebsiteKey ? await this.TryCreateWebsiteKeyAsync(cancellationToken).ConfigureAwait(false) : null;
            return new(HostAccountStatus.Done, websiteKey);
        }
        finally
        {
            this._gate.Release();
        }
    }

    private async Task<string?> TryCreateWebsiteKeyAsync(CancellationToken cancellationToken)
    {
        if (this._apiKeys is null)
        {
            return null;
        }

        try
        {
            // After the setup mode's keys were disabled, so this one stays enabled.
            var key = ApiKeyGenerator.GenerateKey();
            await this._apiKeys.AddAsync(
                new ApiKey
                {
                    Id = Guid.NewGuid(),
                    Name = WebsiteKeyName,
                    KeyHash = ApiKeyGenerator.Hash(key),
                    KeyPrefix = ApiKeyGenerator.GetVisiblePrefix(key),
                    Roles = AdminRoles.Operator,
                },
                cancellationToken).ConfigureAwait(false);
            this._logger.LogInformation("The API key of the player website was created with the host account.");
            return key;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The account is kept; the host makes the key by hand (API keys page).
            this._logger.LogWarning(ex, "The API key of the player website could not be created with the host account.");
            return null;
        }
    }

/// <summary>
    /// Sets a new password for an Administrator (a lost password) and clears its lockout. Only the host computer's
    /// command may call this (see <see cref="HostSetupEndpoints"/>).
    /// </summary>
    /// <param name="name">The login name, or empty for the only Administrator.</param>
    /// <param name="password">The new password.</param>
    /// <param name="confirmation">The password again.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    public async Task<HostAccountStatus> ResetPasswordAsync(string? name, string? password, string? confirmation, CancellationToken cancellationToken = default)
    {
        if (this.IsRateLimited())
        {
            return HostAccountStatus.RateLimited;
        }

        if (password is not { Length: >= MinimumPasswordLength and <= MaximumPasswordLength })
        {
            return HostAccountStatus.WeakPassword;
        }

        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            return HostAccountStatus.PasswordsDiffer;
        }

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await this._users.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
            {
                return HostAccountStatus.DatabaseNotReady;
            }

            var admins = (await this._users.GetAllAsync(cancellationToken).ConfigureAwait(false))
                .Where(u => !u.IsDisabled && u.Roles.Split(',', StringSplitOptions.TrimEntries).Contains(AdminRoles.Administrator, StringComparer.OrdinalIgnoreCase))
                .ToList();
            var target = string.IsNullOrWhiteSpace(name)
                ? (admins.Count == 1 ? admins[0] : null)
                : admins.FirstOrDefault(u => string.Equals(u.LoginName, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return HostAccountStatus.NotAllowed;
            }

            using var scope = this._scopes.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            var token = await userManager.GeneratePasswordResetTokenAsync(target).ConfigureAwait(false);
            var result = await userManager.ResetPasswordAsync(target, token, password).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                this._logger.LogWarning("The host account password could not be reset: {Errors}", string.Join(' ', result.Errors.Select(e => e.Code)));
                return HostAccountStatus.Failed;
            }

            await userManager.SetLockoutEndDateAsync(target, null).ConfigureAwait(false);
            await userManager.ResetAccessFailedCountAsync(target).ConfigureAwait(false);
            this._logger.LogWarning("The password of the host account '{LoginName}' was reset with the command on the host computer.", target.LoginName);
            return HostAccountStatus.Done;
        }
        finally
        {
            this._gate.Release();
        }
    }

    private bool IsRateLimited()
    {
        lock (this._attempts)
        {
            var now = this._clock();
            while (this._attempts.Count > 0 && now - this._attempts.Peek() > Window)
            {
                this._attempts.Dequeue();
            }

            if (this._attempts.Count >= AttemptsPerWindow)
            {
                return true;
            }

            this._attempts.Enqueue(now);
            return false;
        }
    }
}
