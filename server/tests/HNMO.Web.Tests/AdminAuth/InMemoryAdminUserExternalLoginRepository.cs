// <copyright file="InMemoryAdminUserExternalLoginRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>
/// In-memory <see cref="IAdminUserExternalLoginRepository"/> for tests, enforcing the same uniqueness,
/// atomic pending-invite claim, and security-stamp rotation semantics as the PostgreSQL store.
/// </summary>
internal sealed class InMemoryAdminUserExternalLoginRepository : IAdminUserExternalLoginRepository
{
    private readonly IAdminUserRepository _users;
    private readonly List<AdminUserExternalLogin> _logins = [];
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemoryAdminUserExternalLoginRepository"/> class.
    /// </summary>
    /// <param name="users">The admin user repository.</param>
    public InMemoryAdminUserExternalLoginRepository(IAdminUserRepository users)
    {
        this._users = users;
    }

    /// <inheritdoc />
    public ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AdminUserExternalLogin>> GetAllAsync(string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            return ValueTask.FromResult<IReadOnlyList<AdminUserExternalLogin>>(
                this._logins.Where(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase))
                    .Select(Clone)
                    .ToList());
        }
    }

    /// <inheritdoc />
    public ValueTask<AdminUserExternalLogin?> GetByUserIdAsync(Guid adminUserId, string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            var found = this._logins.FirstOrDefault(l => l.AdminUserId == adminUserId && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(found is null ? null : Clone(found));
        }
    }

    /// <inheritdoc />
    public ValueTask<AdminUserExternalLogin?> GetBySubjectAsync(string provider, string subject, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            var found = this._logins.FirstOrDefault(l =>
                string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.ProviderSubject, subject, StringComparison.Ordinal));
            return ValueTask.FromResult(found is null ? null : Clone(found));
        }
    }

    /// <inheritdoc />
    public async ValueTask<AdminExternalLoginResolveResult> ResolveOrClaimForLoginAsync(
        string provider,
        string subject,
        string verifiedEmail,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(verifiedEmail))
        {
            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
        }

        var trimmedEmail = verifiedEmail.Trim();
        var normalizedEmail = trimmedEmail.ToLowerInvariant();
        AdminUserExternalLogin? matched = null;
        var claimedInvite = false;

        lock (this._lock)
        {
            matched = this._logins.FirstOrDefault(l =>
                string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.ProviderSubject, subject, StringComparison.Ordinal));
        }

        if (matched is not null)
        {
            var user = await this._users.GetByIdAsync(matched.AdminUserId, cancellationToken).ConfigureAwait(false);
            if (user is null || user.Id == AdminRoles.BootstrapUserId)
            {
                return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
            }

            if (user.IsDisabled)
            {
                return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.UserDisabled, User: user);
            }

            if (user.LockoutEnd is { } lockout && lockout > DateTimeOffset.UtcNow)
            {
                return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.UserLockedOut, User: user);
            }

            var emailUpdated = false;
            lock (this._lock)
            {
                var current = this._logins.FirstOrDefault(l => l.Id == matched.Id);
                if (current is not null)
                {
                    if (!string.Equals(current.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
                        && !this._logins.Any(l => l.Id != current.Id
                            && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(l.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)))
                    {
                        current.NormalizedEmail = normalizedEmail;
                        current.VerifiedEmail = trimmedEmail;
                        emailUpdated = true;
                    }
                    else
                    {
                        current.VerifiedEmail ??= trimmedEmail;
                    }

                    matched = Clone(current);
                }
            }

            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.Succeeded, matched, user, emailUpdated);
        }

        Guid? pendingUserId = null;
        var now = DateTime.UtcNow;
        lock (this._lock)
        {
            var pending = this._logins.FirstOrDefault(l =>
                string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
                && l.InvitePending
                && l.ProviderSubject is null
                && l.ConsumedAtUtc is null
                && l.ExpiresUtc is { } exp
                && exp > now);
            pendingUserId = pending?.AdminUserId;
        }

        if (pendingUserId is not { } userId || userId == AdminRoles.BootstrapUserId)
        {
            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
        }

        var invitedUser = await this._users.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (invitedUser is null)
        {
            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
        }

        if (invitedUser.IsDisabled)
        {
            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.UserDisabled, User: invitedUser);
        }

        if (invitedUser.LockoutEnd is { } invitedLockout && invitedLockout > DateTimeOffset.UtcNow)
        {
            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.UserLockedOut, User: invitedUser);
        }

        lock (this._lock)
        {
            if (this._logins.Any(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(l.ProviderSubject, subject, StringComparison.Ordinal)))
            {
                return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
            }

            now = DateTime.UtcNow;
            var pending = this._logins.FirstOrDefault(l =>
                l.AdminUserId == userId
                && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
                && l.InvitePending
                && l.ProviderSubject is null
                && l.ConsumedAtUtc is null
                && l.ExpiresUtc is { } exp
                && exp > now);
            if (pending is null)
            {
                return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
            }

            pending.ProviderSubject = subject;
            pending.VerifiedEmail = trimmedEmail;
            pending.InvitePending = false;
            pending.LinkedAtUtc ??= now;
            pending.ConsumedAtUtc = now;
            pending.LastLoginAtUtc = now;
            matched = Clone(pending);
            claimedInvite = true;
        }

        if (claimedInvite && invitedUser.ExternalLoginNotice?.StartsWith(AdminExternalLoginNotice.InvitedKind + "|", StringComparison.Ordinal) == true)
        {
            invitedUser.ExternalLoginNotice = null;
            await this._users.UpdateAsync(invitedUser, cancellationToken).ConfigureAwait(false);
        }

        return new AdminExternalLoginResolveResult(
            claimedInvite ? AdminExternalLoginResolveStatus.ClaimedInvite : AdminExternalLoginResolveStatus.NotLinked,
            matched,
            invitedUser);
    }

    /// <inheritdoc />
    public async ValueTask<AdminExternalLoginMutationResult> BindDirectAsync(
        Guid adminUserId,
        string provider,
        string subject,
        string verifiedEmail,
        Guid? actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (adminUserId == AdminRoles.BootstrapUserId)
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.BootstrapUserNotSupported);
        }

        var user = await this._users.GetByIdAsync(adminUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.NotFound);
        }

        var trimmedEmail = verifiedEmail.Trim();
        var normalizedEmail = trimmedEmail.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.InvalidEmail);
        }

        lock (this._lock)
        {
            if (this._logins.Any(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(l.ProviderSubject, subject, StringComparison.Ordinal)
                    && l.AdminUserId != adminUserId))
            {
                return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.SubjectInUse);
            }

            if (this._logins.Any(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(l.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
                    && l.AdminUserId != adminUserId))
            {
                return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.EmailInUse);
            }

            var existing = this._logins.FirstOrDefault(l => l.AdminUserId == adminUserId && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase));
            var now = DateTime.UtcNow;
            if (existing is not null)
            {
                if (!existing.InvitePending && !string.Equals(existing.ProviderSubject, subject, StringComparison.Ordinal))
                {
                    return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.AlreadyLinked);
                }

                existing.ProviderSubject = subject;
                existing.NormalizedEmail = normalizedEmail;
                existing.VerifiedEmail = trimmedEmail;
                existing.InvitePending = false;
                existing.ExpiresUtc = null;
                existing.LinkedAtUtc ??= now;
                existing.LinkedByUserId = actorUserId;
                return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, Clone(existing));
            }

            var created = new AdminUserExternalLogin
            {
                Id = Guid.NewGuid(),
                AdminUserId = adminUserId,
                Provider = provider,
                ProviderSubject = subject,
                NormalizedEmail = normalizedEmail,
                VerifiedEmail = trimmedEmail,
                InvitePending = false,
                CreatedAtUtc = now,
                LinkedAtUtc = now,
                LinkedByUserId = actorUserId,
            };
            this._logins.Add(created);
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, Clone(created));
        }
    }

    /// <inheritdoc />
    public async ValueTask<AdminExternalLoginMutationResult> CreateInviteAsync(
        Guid adminUserId,
        string provider,
        string email,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (adminUserId == AdminRoles.BootstrapUserId)
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.BootstrapUserNotSupported);
        }

        var user = await this._users.GetByIdAsync(adminUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.NotFound);
        }

        var trimmedEmail = email.Trim();
        var normalizedEmail = trimmedEmail.ToLowerInvariant();
        if (!HNMO.Web.AdminPanel.Auth.FirstHostAccountService.IsValidEmail(normalizedEmail))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.InvalidEmail);
        }

        var actorUser = actorUserId == Guid.Empty
            ? null
            : await this._users.GetByIdAsync(actorUserId, cancellationToken).ConfigureAwait(false);
        var actorName = actorUser?.LoginName ?? "admin";

        AdminExternalLoginMutationResult result;
        var now = DateTime.UtcNow;
        var expiresUtc = now.AddHours(24);
        lock (this._lock)
        {
            if (this._logins.Any(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(l.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
                    && l.AdminUserId != adminUserId))
            {
                return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.EmailInUse);
            }

            var existing = this._logins.FirstOrDefault(l => l.AdminUserId == adminUserId && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                if (!existing.InvitePending && existing.ProviderSubject is not null)
                {
                    return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.AlreadyLinked);
                }

                existing.NormalizedEmail = normalizedEmail;
                existing.VerifiedEmail = null;
                existing.InvitePending = true;
                existing.ProviderSubject = null;
                existing.CreatedAtUtc = now;
                existing.ExpiresUtc = expiresUtc;
                existing.ConsumedAtUtc = null;
                existing.LinkedAtUtc = null;
                existing.LinkedByUserId = actorUserId;
                result = new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, Clone(existing));
            }
            else
            {
                var created = new AdminUserExternalLogin
                {
                    Id = Guid.NewGuid(),
                    AdminUserId = adminUserId,
                    Provider = provider,
                    ProviderSubject = null,
                    NormalizedEmail = normalizedEmail,
                    VerifiedEmail = null,
                    InvitePending = true,
                    CreatedAtUtc = now,
                    ExpiresUtc = expiresUtc,
                    ConsumedAtUtc = null,
                    LinkedAtUtc = null,
                    LinkedByUserId = actorUserId,
                };
                this._logins.Add(created);
                result = new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, Clone(created));
            }
        }

        user.ExternalLoginNotice = AdminExternalLoginNotice.Format(
            AdminExternalLoginNotice.InvitedKind,
            trimmedEmail,
            actorName,
            now);
        await this._users.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public async ValueTask<bool> UnlinkAsync(
        Guid adminUserId,
        string provider = ExternalLoginProviders.Google,
        string? actorLoginName = null,
        CancellationToken cancellationToken = default)
    {
        AdminUserExternalLogin? removedEntry;
        lock (this._lock)
        {
            removedEntry = this._logins.FirstOrDefault(l => l.AdminUserId == adminUserId && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase));
            if (removedEntry is not null)
            {
                this._logins.Remove(removedEntry);
            }
        }

        if (removedEntry is not null)
        {
            var user = await this._users.GetByIdAsync(adminUserId, cancellationToken).ConfigureAwait(false);
            if (user is not null)
            {
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                if (!string.IsNullOrWhiteSpace(actorLoginName)
                    && !string.Equals(actorLoginName.Trim(), user.LoginName, StringComparison.OrdinalIgnoreCase))
                {
                    var emailForNotice = !string.IsNullOrWhiteSpace(removedEntry.VerifiedEmail)
                        ? removedEntry.VerifiedEmail
                        : removedEntry.NormalizedEmail;
                    user.ExternalLoginNotice = AdminExternalLoginNotice.Format(
                        AdminExternalLoginNotice.UnlinkedKind,
                        emailForNotice,
                        actorLoginName,
                        DateTime.UtcNow);
                }
                else if (user.ExternalLoginNotice?.StartsWith(AdminExternalLoginNotice.InvitedKind + "|", StringComparison.Ordinal) == true)
                {
                    user.ExternalLoginNotice = null;
                }

                await this._users.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public ValueTask RecordLoginTimestampAsync(Guid loginId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            var existing = this._logins.FirstOrDefault(l => l.Id == loginId);
            if (existing is not null)
            {
                existing.LastLoginAtUtc = utcNow;
            }
        }

        return ValueTask.CompletedTask;
    }

    private static AdminUserExternalLogin Clone(AdminUserExternalLogin source) => new()
    {
        Id = source.Id,
        AdminUserId = source.AdminUserId,
        Provider = source.Provider,
        ProviderSubject = source.ProviderSubject,
        NormalizedEmail = source.NormalizedEmail,
        VerifiedEmail = source.VerifiedEmail,
        InvitePending = source.InvitePending,
        CreatedAtUtc = source.CreatedAtUtc,
        LinkedAtUtc = source.LinkedAtUtc,
        LinkedByUserId = source.LinkedByUserId,
        LastLoginAtUtc = source.LastLoginAtUtc,
        ExpiresUtc = source.ExpiresUtc,
        ConsumedAtUtc = source.ConsumedAtUtc,
    };
}
