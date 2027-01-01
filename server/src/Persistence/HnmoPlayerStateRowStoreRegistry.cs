// <copyright file="HnmoPlayerStateRowStoreRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Global registry linking per-state-file stores to PostgreSQL when available, or isolated in-memory backends in tests.
/// </summary>
public static class HnmoPlayerStateRowStoreRegistry
{
    private static readonly ConcurrentDictionary<string, IHnmoPlayerStateRowBackend> Backends = new(StringComparer.OrdinalIgnoreCase);
    private static Func<string, IHnmoPlayerStateRowBackend>? _postgresFactory;
    private static Func<IReadOnlyList<IHnmoPlayerStateRowBackend>>? _otherSeasonBackendsFactory;
    private static Func<Exception, bool>? _isMissingDatabaseException;

    /// <summary>Gets a value indicating whether a PostgreSQL row backend factory is configured.</summary>
    public static bool HasPostgresFactory => TestWorldScope.Current is null && Volatile.Read(ref _postgresFactory) is not null;

    /// <summary>Configures the PostgreSQL backend factory for non-empty file keys.</summary>
    /// <param name="factory">Factory returning a PostgreSQL backend.</param>
    public static void ConfigurePostgresFactory(Func<string, IHnmoPlayerStateRowBackend> factory)
    {
        Volatile.Write(ref _postgresFactory, factory);
    }

    /// <summary>Configures a factory returning row backends for other seasons' databases (for migrating legacy account claims).</summary>
    /// <param name="factory">Factory returning other seasons' row backends, or <c>null</c>.</param>
    public static void ConfigureOtherSeasonBackendsFactory(Func<IReadOnlyList<IHnmoPlayerStateRowBackend>>? factory)
    {
        Volatile.Write(ref _otherSeasonBackendsFactory, factory);
    }

    /// <summary>Returns row backends for other seasons' databases when configured.</summary>
    /// <returns>Other seasons' row backends.</returns>
    public static IReadOnlyList<IHnmoPlayerStateRowBackend> GetOtherSeasonBackends()
        => Volatile.Read(ref _otherSeasonBackendsFactory)?.Invoke() ?? [];

    /// <summary>Configures a predicate identifying exceptions that mean a database does not exist.</summary>
    /// <param name="detector">Predicate returning <c>true</c> when the exception means the database does not exist, or <c>null</c>.</param>
    public static void ConfigureMissingDatabaseDetector(Func<Exception, bool>? detector)
    {
        Volatile.Write(ref _isMissingDatabaseException, detector);
    }

    /// <summary>Returns <c>true</c> when <paramref name="exception"/> indicates the target database does not exist.</summary>
    /// <param name="exception">The exception thrown by a row backend.</param>
    /// <returns><c>true</c> when the database does not exist; otherwise <c>false</c>.</returns>
    public static bool IsMissingDatabaseException(Exception exception)
        => exception is HnmoDatabaseNotFoundException
           || (Volatile.Read(ref _isMissingDatabaseException)?.Invoke(exception) ?? false);

    /// <summary>Clears any configured PostgreSQL factory (for isolated unit tests).</summary>
    public static void ResetForTests()
    {
        Volatile.Write(ref _postgresFactory, null);
        Volatile.Write(ref _otherSeasonBackendsFactory, null);
        Volatile.Write(ref _isMissingDatabaseException, null);
        Backends.Clear();
    }

    /// <summary>Resolves or creates the <see cref="IHnmoPlayerStateRowBackend"/> for <paramref name="stateKey"/>.</summary>
    /// <param name="stateKey">State file path or empty string for in-memory isolation.</param>
    /// <returns>Backend instance.</returns>
    public static IHnmoPlayerStateRowBackend GetBackend(string? stateKey)
    {
        if (string.IsNullOrWhiteSpace(stateKey))
        {
            return new InMemoryHnmoPlayerStateRowBackend();
        }

        var normalized = stateKey.Trim();
        if (TestWorldScope.Current is { } testWorld)
        {
            return (IHnmoPlayerStateRowBackend)testWorld.Stores.GetOrAdd(normalized, static _ => new InMemoryHnmoPlayerStateRowBackend());
        }

        return Backends.GetOrAdd(normalized, k =>
        {
            var backend = _postgresFactory is not null ? _postgresFactory(k) : new InMemoryHnmoPlayerStateRowBackend();
            backend.EnsureSchema();
            return backend;
        });
    }

    /// <summary>Registers an explicit backend for <paramref name="stateKey"/> (used in integration tests).</summary>
    /// <param name="stateKey">Normalized file path key.</param>
    /// <param name="backend">Backend instance.</param>
    public static void RegisterBackend(string stateKey, IHnmoPlayerStateRowBackend backend)
    {
        backend.EnsureSchema();
        Backends[stateKey.Trim()] = backend;
    }

    /// <summary>Runs archival across all registered backends.</summary>
    /// <param name="cutoffUtc">Archive items expired on or before this UTC time.</param>
    /// <param name="feature">Optional feature filter.</param>
    /// <returns>Total archived row count.</returns>
    public static int ArchiveAll(DateTime cutoffUtc, string? feature = null) =>
        Backends.Values.Distinct().Sum(b => b.ArchiveExpired(cutoffUtc, feature));
}

/// <summary>
/// Exception indicating that a target database does not exist (as opposed to being busy, slow, or unreachable).
/// </summary>
public sealed class HnmoDatabaseNotFoundException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="HnmoDatabaseNotFoundException"/> class.</summary>
    /// <param name="message">The error message.</param>
    public HnmoDatabaseNotFoundException(string message)
        : base(message)
    {
    }
}
