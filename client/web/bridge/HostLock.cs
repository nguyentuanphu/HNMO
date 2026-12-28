// <copyright file="HostLock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.IO;
using HNMO.Interfaces;

namespace HNMO.Web;

/// <summary>
/// The emergency lock of this computer: while <c>save/host-lock.json</c> is there, the launcher starts no game server,
/// after a restart of HNMO or of the computer too. What the file holds doesn't matter, so a damaged one can neither
/// lift the lock nor keep it: <see cref="Unlock"/> takes the file away.
/// </summary>
/// <param name="path">The lock file.</param>
internal sealed class HostLock(string path)
{
    /// <summary>The state while the file couldn't be written or deleted; it counts until HNMO ends.</summary>
    private bool? _unsaved;

    /// <summary>Gets a value indicating whether HNMO is locked.</summary>
    public bool IsLocked
    {
        get
        {
            if (this._unsaved is { } unsaved)
            {
                return unsaved;
            }

            try
            {
                _ = File.GetAttributes(path);
                return true;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
    }

    /// <summary>Locks HNMO.</summary>
    /// <returns><c>false</c> when the lock couldn't be saved: it only holds until HNMO ends.</returns>
    public bool Lock()
    {
        this._unsaved = true;
        try
        {
            SharedStateFile.Replace(path, $"{{ \"lockedUtc\": \"{DateTimeOffset.UtcNow:O}\" }}");
            this._unsaved = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Unlocks HNMO.</summary>
    /// <returns><c>false</c> when the lock file couldn't be deleted: HNMO is unlocked until it ends.</returns>
    public bool Unlock()
    {
        this._unsaved = false;
        try
        {
            File.Delete(path);
            this._unsaved = null;
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            this._unsaved = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
