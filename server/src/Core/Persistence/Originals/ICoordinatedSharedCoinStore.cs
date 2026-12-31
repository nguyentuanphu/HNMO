// <copyright file="ICoordinatedSharedCoinStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>A store which can prepare a change of coins, so that it counts together with the save in the own realm, or not at all.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public interface ICoordinatedSharedCoinStore : ISharedAccountStore
{
    /// <summary>Prepares a change.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="change">The change.</param>
    /// <param name="gid">The name of the change.</param>
    /// <param name="operationLockKey">The key of its lock.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The prepared change; <c>null</c> without an account or enough coins. Then nothing is taken.</returns>
    ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default);

    /// <summary>Completes a change. It may be repeated.</summary>
    /// <param name="gid">The name of the change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default);

    /// <summary>Drops a change. It may be repeated.</summary>
    /// <param name="gid">The name of the change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default);

    /// <summary>Gets the open changes of a realm.</summary>
    /// <param name="realmId">The realm.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Their names.</returns>
    ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default);

    /// <summary>Gets open prepared transaction names belonging to other realms without modifying them.</summary>
    /// <param name="realmId">The current realm identifier to exclude.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Their names.</returns>
    ValueTask<IReadOnlyList<string>> ListOtherRealmPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
        => new([]);

    /// <summary>Tries to become the only one who repairs open changes of a realm. It doesn't wait.</summary>
    /// <param name="realmId">The realm.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The lock; <c>null</c> if somebody else has it.</returns>
    ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default);

    /// <summary>Tries to lock a change. It doesn't wait.</summary>
    /// <param name="operationLockKey">The key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The lock; <c>null</c> if somebody still works on the change.</returns>
    ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default);
}
