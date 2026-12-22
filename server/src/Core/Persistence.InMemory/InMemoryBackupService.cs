// <copyright file="InMemoryBackupService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.IO;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Writes a backup of the data in memory. It can't be restored there.</summary>
/// <param name="contextProvider">The provider of the contexts.</param>
/// <param name="adminUsers">The users of the administration.</param>
/// <remarks>Unconfirmed: that everything but the restore is the same as in <see cref="BackupService"/>.</remarks>
public class InMemoryBackupService(IPersistenceContextProvider contextProvider, IAdminUserRepository adminUsers) : BackupService(contextProvider, adminUsers)
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override Task RestoreBackupAsync(Stream inputStream, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("A backup can't be restored into the memory.");
}
