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
        lock (this._lock)
        {
            var pending = this._logins.FirstOrDefault(l =>
                string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
                && l.InvitePending
                && l.ProviderSubject is null);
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

            var pending = this._logins.FirstOrDefault(l =>
                l.AdminUserId == userId
                && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.NormalizedEmail, normalizedEmail, StringComparison.Ordinal)
                && l.InvitePending
                && l.ProviderSubject is null);
            if (pending is null)
            {
                return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
            }

            var now = DateTime.UtcNow;
            pending.ProviderSubject = subject;
            pending.VerifiedEmail = trimmedEmail;
            pending.InvitePending = false;
            pending.LinkedAtUtc ??= now;
            pending.LastLoginAtUtc = now;
            matched = Clone(pending);
            claimedInvite = true;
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

        var normalizedEmail = email.Trim().ToLowerInvariant();
        if (!HNMO.Web.AdminPanel.Auth.FirstHostAccountService.IsValidEmail(normalizedEmail))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.InvalidEmail);
        }

        lock (this._lock)
        {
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
                if (!existing.InvitePending && existing.ProviderSubject is not null)
                {
                    return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.AlreadyLinked);
                }

                existing.NormalizedEmail = normalizedEmail;
                existing.VerifiedEmail = null;
                existing.InvitePending = true;
                existing.ProviderSubject = null;
                existing.LinkedAtUtc = null;
                existing.LinkedByUserId = actorUserId;
                return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, Clone(existing));
            }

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
                LinkedAtUtc = null,
                LinkedByUserId = actorUserId,
            };
            this._logins.Add(created);
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, Clone(created));
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> UnlinkAsync(Guid adminUserId, string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default)
    {
        bool removed;
        lock (this._lock)
        {
            removed = this._logins.RemoveAll(l => l.AdminUserId == adminUserId && string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)) > 0;
        }

        if (removed)
        {
            var user = await this._users.GetByIdAsync(adminUserId, cancellationToken).ConfigureAwait(false);
            if (user is not null)
            {
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                await this._users.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
            }
        }

        return removed;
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
    };
}
