// <copyright file="AccountWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited write operations for player accounts (§2.4.2).</summary>
public sealed class AccountWriteOperations(
    AdminOperationExecutor executor,
    AccountWriteOperations.IAccountMutationStore? store = null)
{
    /// <summary>Abstraction for mutating player accounts.</summary>
    public interface IAccountMutationStore
    {
        /// <summary>Creates a new account.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="password">The plaintext password.</param>
        /// <param name="email">Optional email address.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The created account.</returns>
        Task<Account> CreateAsync(string loginName, string password, string? email, CancellationToken cancellationToken);

        /// <summary>Updates the state of <paramref name="loginName"/>.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="state">The new state.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if found and updated.</returns>
        Task<bool> SetStateAsync(string loginName, AccountState state, CancellationToken cancellationToken);

        /// <summary>Resets the password of <paramref name="loginName"/>.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="newPassword">The new password.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if found and updated.</returns>
        Task<bool> ResetPasswordAsync(string loginName, string newPassword, CancellationToken cancellationToken);

        /// <summary>Soft-deletes <paramref name="loginName"/>.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if found and soft-deleted.</returns>
        Task<bool> SoftDeleteAsync(string loginName, CancellationToken cancellationToken);

        /// <summary>Restores a soft-deleted account.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if found and restored.</returns>
        Task<bool> RestoreAsync(string loginName, CancellationToken cancellationToken);

        /// <summary>Permanently deletes an account.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if found and deleted.</returns>
        Task<bool> PermanentDeleteAsync(string loginName, CancellationToken cancellationToken);

        /// <summary>Sets the retention window for soft-deleted accounts.</summary>
        /// <param name="retentionDays">Retention days.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task SetDeletionRetentionDaysAsync(int retentionDays, CancellationToken cancellationToken)
            => Task.CompletedTask;

        /// <summary>Purges expired soft-deleted accounts.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The number of purged accounts.</returns>
        Task<int> PurgeExpiredDeletedAccountsAsync(CancellationToken cancellationToken)
            => Task.FromResult(0);
    }

    /// <summary>Creates an account (<c>Operator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The plaintext password.</param>
    /// <param name="email">Optional email address.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Summary of the created account.</returns>
    public ValueTask<object> CreateAsync(string loginName, string password, string? email = null, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "accounts_create",
            new { loginName, password, email },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(password))
                {
                    throw new AdminOperationException("Login name and password are required.", AdminOperationErrorKind.InvalidInput);
                }

                if (!AccountPasswordRules.IsValid(password))
                {
                    throw new AdminOperationException(AccountPasswordRules.ValidationErrorMessage, AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                var created = await store.CreateAsync(loginName, password, email, cancellationToken).ConfigureAwait(false);
                return new { created.LoginName, State = created.State.ToString() };
            },
            cancellationToken);

    /// <summary>Sets an account's state (<c>Operator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="state">The new state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> SetStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "accounts_set_state",
            new { loginName, state = state.ToString() },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(loginName))
                {
                    throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (!Enum.IsDefined(state))
                {
                    throw new AdminOperationException($"Unknown account state '{state}'.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await store.SetStateAsync(loginName, state, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
                }

                return new { loginName, state = state.ToString() };
            },
            cancellationToken);

    /// <summary>Resets an account's password (<c>Operator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> ResetPasswordAsync(string loginName, string newPassword, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "accounts_reset_password",
            new { loginName, newPassword },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(loginName))
                {
                    throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (!AccountPasswordRules.IsValid(newPassword))
                {
                    throw new AdminOperationException(AccountPasswordRules.ValidationErrorMessage, AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await store.ResetPasswordAsync(loginName, newPassword, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
                }

                return new { loginName, reset = true };
            },
            cancellationToken);

    /// <summary>Soft-deletes an account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> SoftDeleteAsync(string loginName, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "accounts_soft_delete",
            new { loginName },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(loginName))
                {
                    throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await store.SoftDeleteAsync(loginName, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
                }

                return new { loginName, softDeleted = true };
            },
            cancellationToken);

    /// <summary>Restores a soft-deleted account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> RestoreAsync(string loginName, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "accounts_restore",
            new { loginName },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(loginName))
                {
                    throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await store.RestoreAsync(loginName, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
                }

                return new { loginName, restored = true };
            },
            cancellationToken);

    /// <summary>Permanently deletes an account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> PermanentDeleteAsync(string loginName, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "accounts_permanent_delete",
            new { loginName },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(loginName))
                {
                    throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await store.PermanentDeleteAsync(loginName, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
                }

                return new { loginName, deleted = true };
            },
            cancellationToken);

    /// <summary>Sets the soft-deleted account retention period in days (<c>Administrator</c>).</summary>
    /// <param name="retentionDays">Retention days (<c>&gt;= 0</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> SetDeletionRetentionDaysAsync(int retentionDays, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "accounts_delete_retention",
            new { retentionDays },
            async _ =>
            {
                if (retentionDays < 0)
                {
                    throw new AdminOperationException("Retention days must be non-negative.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await store.SetDeletionRetentionDaysAsync(retentionDays, cancellationToken).ConfigureAwait(false);
                return new { retentionDays };
            },
            cancellationToken);

    /// <summary>Purges expired soft-deleted accounts (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> PurgeExpiredDeletedAccountsAsync(CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "accounts_purge_expired",
            new { },
            async _ =>
            {
                if (store is null)
                {
                    throw new AdminOperationException("Account store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                var purged = await store.PurgeExpiredDeletedAccountsAsync(cancellationToken).ConfigureAwait(false);
                return new { purged };
            },
            cancellationToken);
}
