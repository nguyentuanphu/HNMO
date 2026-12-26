// <copyright file="BackupFilesCopy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.ExceptionServices;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

namespace HNMO.Web;

/// <summary>
/// The files of the save folder at the moment of the databases in a backup. The dumps can take minutes; files read after
/// them would already know of gift codes and missions whose items the dumps don't have.
/// The copies are in the save folder, readable only for the user of the server, and go when the backup ends.
/// </summary>
internal sealed class BackupFilesCopy(string saveDirectory, ILogger logger) : IDisposable
{
    private static readonly ConcurrentDictionary<string, bool> InUse = new(StringComparer.OrdinalIgnoreCase);

    private string? _directory;
    private ExceptionDispatchInfo? _error;

    /// <summary>Copies the files. An error is kept for <see cref="GetDirectory"/>, so that it doesn't end the database dump.</summary>
    public void Take()
    {
        try
        {
            this.DeleteLeftovers();
            var directory = Path.Combine(Path.GetFullPath(saveDirectory), $"{ControlOperations.BackupFilesCopyPrefix}{Guid.NewGuid():N}.tmp");
            InUse[directory] = true;
            this._directory = directory;
            Directory.CreateDirectory(directory);
            OwnerOnlyPermissions.RestrictDirectory(directory, logger);
            ControlOperations.CopyBackupFiles(saveDirectory, directory);
        }
        catch (Exception ex)
        {
            this._error = ExceptionDispatchInfo.Capture(ex);
        }
    }

    /// <summary>Gets the folder with the copies.</summary>
    /// <returns>The folder; <c>null</c> when no database was read, so that the files of now are right.</returns>
    /// <remarks>Throws the error of <see cref="Take"/>: a backup without one of its files must fail.</remarks>
    public string? GetDirectory()
    {
        this._error?.Throw();
        return this._directory;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._directory is { } directory)
        {
            this._directory = null;
            this.Delete(directory);
            InUse.TryRemove(directory, out _);
        }
    }

    private void DeleteLeftovers()
    {
        foreach (var directory in Directory.EnumerateDirectories(Path.GetFullPath(saveDirectory), $"{ControlOperations.BackupFilesCopyPrefix}*.tmp"))
        {
            if (!InUse.ContainsKey(directory))
            {
                this.Delete(directory); // of a backup which a crash ended
            }
        }
    }

    private void Delete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The temporary copy of a backup could not be deleted; the next backup tries it again.");
        }
    }
}
