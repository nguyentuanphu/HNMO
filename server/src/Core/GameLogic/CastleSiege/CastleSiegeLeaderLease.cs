// <copyright file="CastleSiegeLeaderLease.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

/// <summary>Cross-process exclusive file-lock lease ensuring only one local process decides the siege for a database.</summary>
public sealed class CastleSiegeLeaderLease : ICastleSiegeLeaderLease
{
    private readonly Lock _lock = new();
    private readonly string _lockFilePath;
    private FileStream? _stream;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="CastleSiegeLeaderLease"/> class.</summary>
    /// <param name="databaseKey">A stable, credential-free key identifying the database.</param>
    /// <param name="lockDirectory">Optional directory override for lock files.</param>
    public CastleSiegeLeaderLease(string databaseKey, string? lockDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseKey);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(databaseKey)));
        var directory = lockDirectory ?? Path.Combine(Path.GetTempPath(), "hnmo-castle-siege-locks");
        Directory.CreateDirectory(directory);
        this._lockFilePath = Path.Combine(directory, $"siege-{hash}.lock");
    }

    /// <inheritdoc />
    public event Action? LeaseLost
    {
        add
        {
        }

        remove
        {
        }
    }

    /// <inheritdoc />
    public bool IsHeld
    {
        get
        {
            lock (this._lock)
            {
                return this._stream is not null && !this._disposed;
            }
        }
    }

    /// <inheritdoc />
    public bool TryAcquire()
    {
        lock (this._lock)
        {
            if (this._disposed)
            {
                return false;
            }

            if (this._stream is not null)
            {
                return true;
            }

            try
            {
                this._stream = new FileStream(this._lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <inheritdoc />
    public void Release()
    {
        lock (this._lock)
        {
            this.DisposeStreamLocked();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (this._lock)
        {
            this._disposed = true;
            this.DisposeStreamLocked();
        }
    }

    private void DisposeStreamLocked()
    {
        if (this._stream is null)
        {
            return;
        }

        try
        {
            this._stream.Dispose();
        }
        finally
        {
            this._stream = null;
        }
    }
}
