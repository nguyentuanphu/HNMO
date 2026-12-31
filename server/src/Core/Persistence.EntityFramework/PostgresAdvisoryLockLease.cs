// <copyright file="PostgresAdvisoryLockLease.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Buffers.Binary;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Npgsql;

/// <summary>
/// Holds a PostgreSQL session-level advisory lock on a dedicated non-pooled connection so multiple processes
/// sharing one database cannot lead the same singleton workflow at the same time.
/// </summary>
public sealed class PostgresAdvisoryLockLease : IDisposable
{
    private const string TryAdvisoryLockSql = "SELECT pg_try_advisory_lock(@key)";
    private const string AdvisoryUnlockSql = "SELECT pg_advisory_unlock(@key)";
    private const string PingSql = "SELECT 1";
    private const string KeyPrefix = "hnmo-castle-siege:";
    private const int DefaultKeepAliveSeconds = 15;

    private readonly Lock _lock = new();
    private readonly string _dedicatedConnectionString;
    private NpgsqlConnection? _connection;
    private bool _held;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="PostgresAdvisoryLockLease"/> class.</summary>
    /// <param name="connectionString">The PostgreSQL connection string for the database coordinating leadership.</param>
    /// <param name="fallbackScope">Optional scope used when host/database cannot be extracted from <paramref name="connectionString"/>.</param>
    /// <param name="lockKey">Optional explicit advisory lock key override.</param>
    public PostgresAdvisoryLockLease(string connectionString, string? fallbackScope = null, long? lockKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
        };
        if (builder.KeepAlive == 0)
        {
            builder.KeepAlive = DefaultKeepAliveSeconds;
        }

        this._dedicatedConnectionString = builder.ConnectionString;
        this.LockKey = lockKey ?? ComputeLockKeyFromConnectionString(connectionString, fallbackScope);
    }

    /// <summary>Occurs when a previously held advisory lock connection drops unexpectedly.</summary>
    public event Action? LeaseLost;

    /// <summary>Gets the 64-bit PostgreSQL advisory lock key used by this lease.</summary>
    public long LockKey { get; }

    /// <summary>Gets a value indicating whether the advisory lock is currently held on an open connection.</summary>
    public bool IsHeld
    {
        get
        {
            NpgsqlConnection? dead = null;
            bool isHeld;
            lock (this._lock)
            {
                if (this._held && !this._disposed && this._connection is { } conn && (conn.State & ConnectionState.Open) != 0)
                {
                    isHeld = true;
                }
                else
                {
                    if (this._connection is { } stale)
                    {
                        stale.StateChange -= this.OnConnectionStateChange;
                        this._connection = null;
                        dead = stale;
                    }

                    this._held = false;
                    isHeld = false;
                }
            }

            if (dead is not null)
            {
                DisposeConnectionQuietly(dead);
            }

            return isHeld;
        }
    }

    /// <summary>Computes a deterministic 64-bit advisory lock key for the given logical scope.</summary>
    /// <param name="scope">The logical scope identifier (for example, <c>host:port/database</c>).</param>
    /// <returns>A stable 64-bit signed key for <c>pg_try_advisory_lock</c>.</returns>
    public static long ComputeLockKey(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(KeyPrefix + scope.Trim().ToLowerInvariant()));
        return BinaryPrimitives.ReadInt64BigEndian(hash);
    }

    /// <summary>Computes a normalized advisory lock key from a PostgreSQL connection string.</summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <param name="fallbackScope">Optional fallback scope when host or database is missing.</param>
    /// <returns>A stable 64-bit signed key shared by processes targeting the same database.</returns>
    public static long ComputeLockKeyFromConnectionString(string connectionString, string? fallbackScope = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            if (!string.IsNullOrWhiteSpace(builder.Database))
            {
                var host = builder.Host?.Trim().ToLowerInvariant() ?? string.Empty;
                var database = builder.Database.Trim().ToLowerInvariant();
                return ComputeLockKey($"{host}:{builder.Port}/{database}");
            }
        }
        catch (ArgumentException)
        {
            // Fall through to fallback scope or raw normalized string.
        }

        return ComputeLockKey(string.IsNullOrWhiteSpace(fallbackScope) ? connectionString : fallbackScope);
    }

    /// <summary>Attempts to acquire the advisory lock, or verifies the existing session is still alive if already held.</summary>
    /// <returns><c>true</c> if this instance holds the lock on a live PostgreSQL session; otherwise <c>false</c>.</returns>
    public bool TryAcquire()
    {
        NpgsqlConnection? existing = null;
        lock (this._lock)
        {
            if (this._disposed)
            {
                return false;
            }

            if (this._held && this._connection is { } open && (open.State & ConnectionState.Open) != 0)
            {
                existing = open;
            }
            else
            {
                this.DetachLocked(out var stale);
                if (stale is not null)
                {
                    DisposeConnectionQuietly(stale);
                }
            }
        }

        if (existing is not null)
        {
            if (this.VerifyAlive(existing))
            {
                return true;
            }

            NpgsqlConnection? dead = null;
            lock (this._lock)
            {
                if (ReferenceEquals(this._connection, existing))
                {
                    this.DetachLocked(out dead);
                }
            }

            if (dead is not null)
            {
                DisposeConnectionQuietly(dead);
            }

            return false;
        }

        var connection = new NpgsqlConnection(this._dedicatedConnectionString);
        try
        {
            connection.Open();
            using var cmd = new NpgsqlCommand(TryAdvisoryLockSql, connection);
            cmd.Parameters.AddWithValue("key", this.LockKey);
            var acquired = cmd.ExecuteScalar() is true;
            if (!acquired)
            {
                DisposeConnectionQuietly(connection);
                return false;
            }

            bool racedDisposed;
            lock (this._lock)
            {
                racedDisposed = this._disposed || this._connection is not null;
                if (!racedDisposed)
                {
                    connection.StateChange += this.OnConnectionStateChange;
                    this._connection = connection;
                    this._held = true;
                }
            }

            if (racedDisposed)
            {
                this.UnlockAndDispose(connection);
                return false;
            }

            return true;
        }
        catch (NpgsqlException)
        {
            DisposeConnectionQuietly(connection);
            return false;
        }
        catch (TimeoutException)
        {
            DisposeConnectionQuietly(connection);
            return false;
        }
        catch (InvalidOperationException)
        {
            DisposeConnectionQuietly(connection);
            return false;
        }
    }

    /// <summary>Gracefully unlocks and closes the held PostgreSQL advisory lock connection without raising <see cref="LeaseLost"/>.</summary>
    public void Release()
    {
        NpgsqlConnection? connection;
        lock (this._lock)
        {
            this.DetachLocked(out connection);
        }

        if (connection is not null)
        {
            this.UnlockAndDispose(connection);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        NpgsqlConnection? connection;
        lock (this._lock)
        {
            this._disposed = true;
            this.DetachLocked(out connection);
        }

        if (connection is not null)
        {
            this.UnlockAndDispose(connection);
        }
    }

    private static void DisposeConnectionQuietly(NpgsqlConnection connection)
    {
        try
        {
            connection.Dispose();
        }
#pragma warning disable CA1031 // Best-effort cleanup of a dead or rejected lease connection.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private void DetachLocked(out NpgsqlConnection? connection)
    {
        connection = this._connection;
        this._connection = null;
        this._held = false;
        if (connection is not null)
        {
            connection.StateChange -= this.OnConnectionStateChange;
        }
    }

    private bool VerifyAlive(NpgsqlConnection connection)
    {
        try
        {
            if ((connection.State & ConnectionState.Open) == 0)
            {
                return false;
            }

            using var cmd = new NpgsqlCommand(PingSql, connection);
            _ = cmd.ExecuteScalar();
            return true;
        }
        catch (NpgsqlException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void UnlockAndDispose(NpgsqlConnection connection)
    {
        try
        {
            if ((connection.State & ConnectionState.Open) != 0)
            {
                using var cmd = new NpgsqlCommand(AdvisoryUnlockSql, connection);
                cmd.Parameters.AddWithValue("key", this.LockKey);
                cmd.ExecuteNonQuery();
            }
        }
#pragma warning disable CA1031 // Best-effort unlock before closing the owning session connection.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
        finally
        {
            DisposeConnectionQuietly(connection);
        }
    }

    private void OnConnectionStateChange(object sender, StateChangeEventArgs e)
    {
        if ((e.CurrentState & ConnectionState.Open) != 0)
        {
            return;
        }

        NpgsqlConnection? dead = null;
        var shouldNotify = false;
        lock (this._lock)
        {
            if (sender is not NpgsqlConnection conn || !ReferenceEquals(conn, this._connection))
            {
                return;
            }

            this.DetachLocked(out dead);
            shouldNotify = true;
        }

        if (dead is not null)
        {
            DisposeConnectionQuietly(dead);
        }

        if (shouldNotify)
        {
            this.LeaseLost?.Invoke();
        }
    }
}
