// <copyright file="CastleSiegeOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Castle Siege read and write operations (§2.4.2).</summary>
public sealed class CastleSiegeOperations(
    AdminOperationExecutor executor,
    CastleSiegeOperations.ICastleSiegeAdminStore? store = null)
{
    /// <summary>Abstraction for querying and mutating Castle Siege state.</summary>
    public interface ICastleSiegeAdminStore
    {
        /// <summary>Gets the current Castle Siege state.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The state summary.</returns>
        Task<object> GetStateAsync(CancellationToken cancellationToken);

        /// <summary>Sets Castle Siege tax rates.</summary>
        /// <param name="chaosTaxRate">Chaos Goblin tax rate.</param>
        /// <param name="storeTaxRate">NPC store tax rate.</param>
        /// <param name="huntZoneFee">Hunt zone entry fee.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task SetTaxesAsync(int chaosTaxRate, int storeTaxRate, int huntZoneFee, CancellationToken cancellationToken);

        /// <summary>Clears Castle Siege tribute balance.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task ClearTributeAsync(CancellationToken cancellationToken);

        /// <summary>Removes a guild registration from Castle Siege.</summary>
        /// <param name="serverId">The server ID.</param>
        /// <param name="guildId">The guild ID.</param>
        /// <param name="reason">The reason.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task RemoveRegistrationAsync(int serverId, Guid guildId, string reason, CancellationToken cancellationToken)
            => Task.CompletedTask;

        /// <summary>Resets the Castle Siege cycle.</summary>
        /// <param name="serverId">The server ID.</param>
        /// <param name="reason">The reason.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task ResetCycleAsync(int serverId, string reason, CancellationToken cancellationToken)
            => Task.CompletedTask;

        /// <summary>Sets the Castle Siege owner guild.</summary>
        /// <param name="serverId">The server ID.</param>
        /// <param name="guildName">The guild name.</param>
        /// <param name="reason">The reason.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task SetOwnerAsync(int serverId, string guildName, string reason, CancellationToken cancellationToken)
            => Task.CompletedTask;

        /// <summary>Sets the Castle Siege state.</summary>
        /// <param name="serverId">The server ID.</param>
        /// <param name="state">The target state.</param>
        /// <param name="reason">The reason.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The task.</returns>
        Task SetStateAsync(int serverId, string state, string reason, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    /// <summary>Gets Castle Siege state (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state summary.</returns>
    public async ValueTask<object> GetAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (store is null)
        {
            throw new AdminOperationException("Castle Siege store is unavailable.", AdminOperationErrorKind.Unavailable);
        }

        return await store.GetStateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates Castle Siege tax rates (<c>Operator</c>).</summary>
    /// <param name="chaosTaxRate">Chaos tax rate.</param>
    /// <param name="storeTaxRate">Store tax rate.</param>
    /// <param name="huntZoneFee">Hunt zone fee.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> SetTaxesAsync(int chaosTaxRate, int storeTaxRate, int huntZoneFee, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "castle_siege_set_taxes",
            new { chaosTaxRate, storeTaxRate, huntZoneFee },
            async _ =>
            {
                if (chaosTaxRate < 0 || storeTaxRate < 0 || huntZoneFee < 0)
                {
                    throw new AdminOperationException("Tax rates and fees must be non-negative.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Castle Siege store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await store.SetTaxesAsync(chaosTaxRate, storeTaxRate, huntZoneFee, cancellationToken).ConfigureAwait(false);
                return new { chaosTaxRate, storeTaxRate, huntZoneFee };
            },
            cancellationToken);

    /// <summary>Clears Castle Siege tribute (<c>Operator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> ClearTributeAsync(CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "castle_siege_clear_tribute",
            new { },
            async _ =>
            {
                if (store is null)
                {
                    throw new AdminOperationException("Castle Siege store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await store.ClearTributeAsync(cancellationToken).ConfigureAwait(false);
                return new { cleared = true };
            },
            cancellationToken);

    /// <summary>Removes a guild registration from Castle Siege (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="guildId">The guild ID.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> RemoveRegistrationAsync(int serverId, Guid guildId, string reason, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "castle_siege_remove_registration",
            new { serverId, guildId, reason },
            async _ =>
            {
                if (serverId < 0 || string.IsNullOrWhiteSpace(reason))
                {
                    throw new AdminOperationException("ServerId must be non-negative and reason is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Castle Siege store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await store.RemoveRegistrationAsync(serverId, guildId, reason, cancellationToken).ConfigureAwait(false);
                return new { serverId, guildId, removed = true };
            },
            cancellationToken);

    /// <summary>Resets the Castle Siege cycle (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> ResetCycleAsync(int serverId, string reason, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "castle_siege_reset_cycle",
            new { serverId, reason },
            async _ =>
            {
                if (serverId < 0 || string.IsNullOrWhiteSpace(reason))
                {
                    throw new AdminOperationException("ServerId must be non-negative and reason is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Castle Siege store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await store.ResetCycleAsync(serverId, reason, cancellationToken).ConfigureAwait(false);
                return new { serverId, reset = true };
            },
            cancellationToken);

    /// <summary>Sets the Castle Siege owner guild (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="guildName">The guild name.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> SetOwnerAsync(int serverId, string guildName, string reason, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "castle_siege_set_owner",
            new { serverId, guildName, reason },
            async _ =>
            {
                if (serverId < 0 || string.IsNullOrWhiteSpace(guildName) || string.IsNullOrWhiteSpace(reason))
                {
                    throw new AdminOperationException("ServerId must be non-negative and guildName and reason are required.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Castle Siege store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await store.SetOwnerAsync(serverId, guildName, reason, cancellationToken).ConfigureAwait(false);
                return new { serverId, guildName };
            },
            cancellationToken);

    /// <summary>Sets the Castle Siege state (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="state">The target state.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> SetStateAsync(int serverId, string state, string reason, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "castle_siege_set_state",
            new { serverId, state, reason },
            async _ =>
            {
                if (serverId < 0 || string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(reason))
                {
                    throw new AdminOperationException("ServerId must be non-negative and state and reason are required.", AdminOperationErrorKind.InvalidInput);
                }

                if (store is null)
                {
                    throw new AdminOperationException("Castle Siege store is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await store.SetStateAsync(serverId, state, reason, cancellationToken).ConfigureAwait(false);
                return new { serverId, state };
            },
            cancellationToken);
}
