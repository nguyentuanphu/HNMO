// <copyright file="IInterruptedRestoreRecovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Takes the old database back after a restore which was interrupted while it exchanged the databases.</summary>
public interface IInterruptedRestoreRecovery
{
    /// <summary>
    /// Looks for an interrupted restore, and undoes it. This has to happen before anything checks whether the database exists, before a new restore,
    /// and after one which failed. It's left out when the database is made anew on purpose.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    /// <exception cref="DatabaseCheckFailedException">The server can't be reached.</exception>
    /// <exception cref="InterruptedRestoreException">The old database is there, but can't be taken back.</exception>
    Task RecoverInterruptedRestoreAsync(CancellationToken cancellationToken = default);
}
