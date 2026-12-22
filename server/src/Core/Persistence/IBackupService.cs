// <copyright file="IBackupService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.IO;
using System.Threading;

/// <summary>Writes all data of the server into an archive and brings it back.</summary>
/// <remarks>Unconfirmed: the parameters.</remarks>
public interface IBackupService
{
    /// <summary>Writes a backup.</summary>
    /// <param name="outputStream">The stream which gets the archive. It stays open.</param>
    /// <param name="options">Says what belongs to the backup.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task CreateBackupAsync(Stream outputStream, BackupOptions options, CancellationToken cancellationToken = default);

    /// <summary>Brings the objects of a backup into the store.</summary>
    /// <param name="inputStream">The stream with the archive. It stays open.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task RestoreBackupAsync(Stream inputStream, CancellationToken cancellationToken = default);

    /// <summary>Determines whether an archive has something which can be restored.</summary>
    /// <param name="inputStream">The stream with the archive. It must be able to seek. Its position is the same afterwards.</param>
    /// <returns><c>true</c>, if so; <c>false</c> also if it isn't an archive.</returns>
    bool ContainsRestorableData(Stream inputStream);
}
