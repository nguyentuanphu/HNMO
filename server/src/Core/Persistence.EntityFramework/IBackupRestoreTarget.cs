// <copyright file="IBackupRestoreTarget.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;

/// <summary>Abstraction over database staging and atomic rename steps used by <see cref="BackupService"/>.</summary>
public interface IBackupRestoreTarget
{
    /// <summary>Creates an empty staging database.</summary>
    /// <param name="databaseName">The staging database name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task CreateDatabaseAsync(string databaseName, CancellationToken cancellationToken);

    /// <summary>Loads backup payload bytes into the staging database.</summary>
    /// <param name="databaseName">The staging database name.</param>
    /// <param name="payload">The backup payload.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task LoadPayloadAsync(string databaseName, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken);

    /// <summary>Blocks new connections and closes existing ones on <paramref name="databaseName"/>.</summary>
    /// <param name="databaseName">The database name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task BlockConnectionsAsync(string databaseName, CancellationToken cancellationToken);

    /// <summary>Terminates any still-open connections on <paramref name="databaseName"/> before renaming.</summary>
    /// <param name="databaseName">The database name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task TerminateConnectionsAsync(string databaseName, CancellationToken cancellationToken);

    /// <summary>Allows connections again on <paramref name="databaseName"/>.</summary>
    /// <param name="databaseName">The database name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task AllowConnectionsAsync(string databaseName, CancellationToken cancellationToken);

    /// <summary>Renames a database.</summary>
    /// <param name="fromName">Current name.</param>
    /// <param name="toName">New name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task RenameDatabaseAsync(string fromName, string toName, CancellationToken cancellationToken);

    /// <summary>Drops a database if it exists.</summary>
    /// <param name="databaseName">The database name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task DropDatabaseIfExistsAsync(string databaseName, CancellationToken cancellationToken);
}
