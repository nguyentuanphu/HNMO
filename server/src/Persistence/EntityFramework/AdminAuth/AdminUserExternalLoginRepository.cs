// <copyright file="AdminUserExternalLoginRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// PostgreSQL/EF Core implementation of <see cref="IAdminUserExternalLoginRepository"/> stored in <c>admin."AdminUserExternalLogin"</c>.
/// </summary>
public sealed class AdminUserExternalLoginRepository : IAdminUserExternalLoginRepository
{
    private readonly IAdminUserRepository _users;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminUserExternalLoginRepository"/> class.
    /// </summary>
    /// <param name="users">The admin user repository that owns admin schema migrations.</param>
    public AdminUserExternalLoginRepository(IAdminUserRepository users)
    {
        this._users = users;
    }

    /// <inheritdoc />
    public ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default)
        => this._users.EnsureStorageAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AdminUserExternalLogin>> GetAllAsync(string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        var normalizedProvider = NormalizeProvider(provider);
        await using var context = new AdminPanelContext();
        return await context.AdminUserExternalLogins
            .AsNoTracking()
            .Where(l => l.Provider == normalizedProvider)
            .OrderBy(l => l.CreatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AdminUserExternalLogin?> GetByUserIdAsync(Guid adminUserId, string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var normalizedProvider = NormalizeProvider(provider);
        await using var context = new AdminPanelContext();
        return await context.AdminUserExternalLogins
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AdminUserId == adminUserId && l.Provider == normalizedProvider, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AdminUserExternalLogin?> GetBySubjectAsync(string provider, string subject, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(subject) || !await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var normalizedProvider = NormalizeProvider(provider);
        var trimmedSubject = subject.Trim();
        await using var context = new AdminPanelContext();
        return await context.AdminUserExternalLogins
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.Provider == normalizedProvider && l.ProviderSubject == trimmedSubject, cancellationToken)
            .ConfigureAwait(false);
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

        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.StorageUnavailable);
        }

        var normalizedProvider = NormalizeProvider(provider);
        var trimmedSubject = subject.Trim();
        var trimmedEmail = verifiedEmail.Trim();
        var normalizedEmail = trimmedEmail.ToLowerInvariant();

        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);

        var existing = await context.AdminUserExternalLogins
            .FirstOrDefaultAsync(l => l.Provider == normalizedProvider && l.ProviderSubject == trimmedSubject, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            var user = await context.AdminUsers
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == existing.AdminUserId, cancellationToken)
                .ConfigureAwait(false);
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
            if (!string.Equals(existing.NormalizedEmail, normalizedEmail, StringComparison.Ordinal))
            {
                var emailInUseByOther = await context.AdminUserExternalLogins
                    .AnyAsync(l => l.Id != existing.Id && l.Provider == normalizedProvider && l.NormalizedEmail == normalizedEmail, cancellationToken)
                    .ConfigureAwait(false);
                if (!emailInUseByOther)
                {
                    existing.NormalizedEmail = normalizedEmail;
                    existing.VerifiedEmail = trimmedEmail;
                    emailUpdated = true;
                }
            }
            else if (string.IsNullOrWhiteSpace(existing.VerifiedEmail))
            {
                existing.VerifiedEmail = trimmedEmail;
            }

            if (emailUpdated || context.Entry(existing).State == EntityState.Modified)
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            if (tx is not null)
            {
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.Succeeded, existing, user, emailUpdated);
        }

        // Not bound by sub yet: check ONLY explicit, non-expired, unconsumed pending invitations matching normalizedEmail.
        var now = DateTime.UtcNow;
        var pending = await context.AdminUserExternalLogins
            .FirstOrDefaultAsync(
                l => l.Provider == normalizedProvider
                    && l.NormalizedEmail == normalizedEmail
                    && l.InvitePending
                    && l.ProviderSubject == null
                    && l.ConsumedAtUtc == null
                    && l.ExpiresUtc != null
                    && l.ExpiresUtc > now,
                cancellationToken)
            .ConfigureAwait(false);

        if (pending is null || pending.AdminUserId == AdminRoles.BootstrapUserId)
        {
            return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.NotLinked);
        }

        var invitedUser = await context.AdminUsers
            .FirstOrDefaultAsync(u => u.Id == pending.AdminUserId, cancellationToken)
            .ConfigureAwait(false);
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

        pending.ProviderSubject = trimmedSubject;
        pending.VerifiedEmail = trimmedEmail;
        pending.InvitePending = false;
        pending.LinkedAtUtc ??= now;
        pending.ConsumedAtUtc = now;
        pending.LastLoginAtUtc = now;
        if (invitedUser.ExternalLoginNotice?.StartsWith(AdminExternalLoginNotice.InvitedKind + "|", StringComparison.Ordinal) == true)
        {
            invitedUser.ExternalLoginNotice = null;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.ClaimedInvite, pending, invitedUser);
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

        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(verifiedEmail))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.InvalidEmail);
        }

        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.StorageUnavailable);
        }

        var normalizedProvider = NormalizeProvider(provider);
        var trimmedSubject = subject.Trim();
        var trimmedEmail = verifiedEmail.Trim();
        var normalizedEmail = trimmedEmail.ToLowerInvariant();

        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);

        var userExists = await context.AdminUsers.AnyAsync(u => u.Id == adminUserId, cancellationToken).ConfigureAwait(false);
        if (!userExists)
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.NotFound);
        }

        if (await context.AdminUserExternalLogins.AnyAsync(
                l => l.Provider == normalizedProvider && l.ProviderSubject == trimmedSubject && l.AdminUserId != adminUserId,
                cancellationToken).ConfigureAwait(false))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.SubjectInUse);
        }

        if (await context.AdminUserExternalLogins.AnyAsync(
                l => l.Provider == normalizedProvider && l.NormalizedEmail == normalizedEmail && l.AdminUserId != adminUserId,
                cancellationToken).ConfigureAwait(false))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.EmailInUse);
        }

        var existing = await context.AdminUserExternalLogins
            .FirstOrDefaultAsync(l => l.AdminUserId == adminUserId && l.Provider == normalizedProvider, cancellationToken)
            .ConfigureAwait(false);

        var now = DateTime.UtcNow;
        AdminUserExternalLogin stored;
        if (existing is not null)
        {
            if (!existing.InvitePending && !string.Equals(existing.ProviderSubject, trimmedSubject, StringComparison.Ordinal))
            {
                return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.AlreadyLinked);
            }

            existing.ProviderSubject = trimmedSubject;
            existing.NormalizedEmail = normalizedEmail;
            existing.VerifiedEmail = trimmedEmail;
            existing.InvitePending = false;
            existing.ExpiresUtc = null;
            existing.LinkedAtUtc ??= now;
            existing.LinkedByUserId = actorUserId;
            stored = existing;
        }
        else
        {
            stored = new AdminUserExternalLogin
            {
                Id = Guid.NewGuid(),
                AdminUserId = adminUserId,
                Provider = normalizedProvider,
                ProviderSubject = trimmedSubject,
                NormalizedEmail = normalizedEmail,
                VerifiedEmail = trimmedEmail,
                InvitePending = false,
                CreatedAtUtc = now,
                LinkedAtUtc = now,
                LinkedByUserId = actorUserId,
            };
            context.AdminUserExternalLogins.Add(stored);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, stored);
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

        var trimmedEmail = email?.Trim() ?? string.Empty;
        var normalizedEmail = trimmedEmail.ToLowerInvariant();
        if (!IsValidInviteEmail(normalizedEmail))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.InvalidEmail);
        }

        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.StorageUnavailable);
        }

        var normalizedProvider = NormalizeProvider(provider);
        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);

        var targetUser = await context.AdminUsers.FirstOrDefaultAsync(u => u.Id == adminUserId, cancellationToken).ConfigureAwait(false);
        if (targetUser is null)
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.NotFound);
        }

        if (await context.AdminUserExternalLogins.AnyAsync(
                l => l.Provider == normalizedProvider && l.NormalizedEmail == normalizedEmail && l.AdminUserId != adminUserId,
                cancellationToken).ConfigureAwait(false))
        {
            return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.EmailInUse);
        }

        var actorName = actorUserId == Guid.Empty
            ? "admin"
            : await context.AdminUsers.AsNoTracking()
                .Where(u => u.Id == actorUserId)
                .Select(u => u.LoginName)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false) ?? "admin";

        var existing = await context.AdminUserExternalLogins
            .FirstOrDefaultAsync(l => l.AdminUserId == adminUserId && l.Provider == normalizedProvider, cancellationToken)
            .ConfigureAwait(false);

        var now = DateTime.UtcNow;
        var expiresUtc = now.AddHours(24);
        AdminUserExternalLogin stored;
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
            stored = existing;
        }
        else
        {
            stored = new AdminUserExternalLogin
            {
                Id = Guid.NewGuid(),
                AdminUserId = adminUserId,
                Provider = normalizedProvider,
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
            context.AdminUserExternalLogins.Add(stored);
        }

        targetUser.ExternalLoginNotice = AdminExternalLoginNotice.Format(
            AdminExternalLoginNotice.InvitedKind,
            trimmedEmail,
            actorName,
            now);

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.Succeeded, stored);
    }

    /// <inheritdoc />
    public async ValueTask<bool> UnlinkAsync(
        Guid adminUserId,
        string provider = ExternalLoginProviders.Google,
        string? actorLoginName = null,
        CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var normalizedProvider = NormalizeProvider(provider);
        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);

        var existing = await context.AdminUserExternalLogins
            .FirstOrDefaultAsync(l => l.AdminUserId == adminUserId && l.Provider == normalizedProvider, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            return false;
        }

        context.AdminUserExternalLogins.Remove(existing);
        var user = await context.AdminUsers.FirstOrDefaultAsync(u => u.Id == adminUserId, cancellationToken).ConfigureAwait(false);
        if (user is not null)
        {
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            if (!string.IsNullOrWhiteSpace(actorLoginName)
                && !string.Equals(actorLoginName.Trim(), user.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                var emailForNotice = !string.IsNullOrWhiteSpace(existing.VerifiedEmail)
                    ? existing.VerifiedEmail
                    : existing.NormalizedEmail;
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
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask RecordLoginTimestampAsync(Guid loginId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await using var context = new AdminPanelContext();
        await context.AdminUserExternalLogins
            .Where(l => l.Id == loginId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(l => l.LastLoginAtUtc, utcNow), cancellationToken)
            .ConfigureAwait(false);
    }

    private static string NormalizeProvider(string? provider)
        => string.IsNullOrWhiteSpace(provider) ? ExternalLoginProviders.Google : provider.Trim().ToLowerInvariant();

    private static bool IsValidInviteEmail(string email)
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
}
