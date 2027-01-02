// <copyright file="IFinalAccountDeletion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Deletes an account for good when the seasons have databases of their own.</summary>
public interface IFinalAccountDeletion
{
    /// <summary>
    /// Deletes the account with everything it owns: first in the database of each season, whether it runs or not, and the
    /// shared account last. After an interruption the same call goes on where it stopped.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was done; nothing is deleted for good in a season unless the result says so.</returns>
    ValueTask<FinalAccountDeletionResult> DeleteAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>Deletes non-proof personal leftovers (chat log, whispers, online/licence rows, and player function states) in the single-database topology.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="accountId">The deleted account id.</param>
    /// <param name="characterIds">The deleted character ids.</param>
    /// <param name="characterNames">The deleted character names.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    ValueTask DeleteLeftoversAsync(
        string loginName,
        Guid accountId,
        IReadOnlyList<Guid> characterIds,
        IReadOnlyList<string> characterNames,
        CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

/// <summary>The result of <see cref="IFinalAccountDeletion"/>.</summary>
/// <param name="Obstacle">Why the account is still there; <c>null</c> when it is deleted everywhere.</param>
/// <param name="Season">The season with the obstacle; <c>null</c> for the shared database.</param>
/// <param name="HasDeleted">Whether at least one season's part is gone.</param>
public sealed record FinalAccountDeletionResult(FinalAccountDeletionObstacle? Obstacle, string? Season, bool HasDeleted);

/// <summary>Why an account can't be deleted for good now.</summary>
public enum FinalAccountDeletionObstacle
{
    /// <summary>The shared account isn't banned any more.</summary>
    NotBanned,

    /// <summary>Several accounts have this name, apart from capital letters, or it is a bot: nobody knows which one is meant.</summary>
    NotOnePlayer,

    /// <summary>A coin change or a sale of the account isn't finished yet.</summary>
    OpenPayment,

    /// <summary>A database can't be reached or changed at the moment.</summary>
    DatabaseUnavailable,

    /// <summary>A database refuses the access with the login of this program.</summary>
    AccessRefused,
}
