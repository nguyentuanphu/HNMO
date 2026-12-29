// <copyright file="FileHnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Thin compatibility facade forwarding all state-store operations to the unified <see cref="HnmoStateStore"/> engine.</summary>
/// <param name="season">Optional explicit realm/season identifier; defaults to the active realm.</param>
public sealed class FileHnmoStateStore(string? season = null) : IHnmoStateStore
{
    private readonly HnmoStateStore _inner = new(season);

    /// <summary>Gets the shared default instance.</summary>
    public static IHnmoStateStore Instance => HnmoStateStore.Shared;

    /// <summary>Gets the rolling backup file path for a state file path.</summary>
    /// <param name="stateFilePath">The state file path.</param>
    /// <returns>The <c>.bak</c> path.</returns>
    public static string GetBackupPath(string stateFilePath) => HnmoStateStore.GetBackupPath(stateFilePath);

    /// <summary>Gets the cross-process lock file path for a state file path.</summary>
    /// <param name="stateFilePath">The state file path.</param>
    /// <returns>The <c>.lock</c> path.</returns>
    public static string GetLockPath(string stateFilePath) => HnmoStateStore.GetLockPath(stateFilePath);

    /// <summary>Determines whether <paramref name="filePath"/> is a quarantined corrupt file or transient temp/lock file that should be excluded from valid backups.</summary>
    /// <param name="filePath">The file path to inspect.</param>
    /// <returns><c>true</c> if the file should be excluded; otherwise <c>false</c>.</returns>
    public static bool IsQuarantinedStateFile(string filePath) => HnmoStateStore.IsQuarantinedStateFile(filePath);

    /// <inheritdoc />
    public T? Read<T>(string? fileName, string sectionKey)
        where T : class
        => this._inner.Read<T>(fileName, sectionKey);

    /// <inheritdoc />
    public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
        where T : class
        => this._inner.Update(fileName, sectionKey, update);

    /// <summary>Updates <paramref name="sectionKey"/> only when <paramref name="timestampUtcTicks"/> is at least the stored section timestamp (monotonic merge).</summary>
    /// <typeparam name="T">The section value type.</typeparam>
    /// <param name="fileName">The state file path (or empty for in-memory only).</param>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="timestampUtcTicks">The UTC tick timestamp of the incoming update.</param>
    /// <param name="update">Produces the next value from the current value.</param>
    /// <returns><c>true</c> if applied; <c>false</c> if rejected as stale.</returns>
    public bool TryUpdateWithTimestamp<T>(string? fileName, string sectionKey, long timestampUtcTicks, Func<T?, T> update)
        where T : class
        => this._inner.TryUpdateWithTimestamp(fileName, sectionKey, timestampUtcTicks, update);

    /// <summary>Gets the stored monotonic UTC tick timestamp for <paramref name="sectionKey"/>, or <c>0</c> if absent.</summary>
    /// <param name="fileName">The state file path (or empty for in-memory only).</param>
    /// <param name="sectionKey">The section key.</param>
    /// <returns>The stored UTC tick timestamp.</returns>
    public long GetSectionTimestampUtcTicks(string? fileName, string sectionKey)
        => this._inner.GetSectionTimestampUtcTicks(fileName, sectionKey);

    /// <summary>Lists all quarantined <c>.corrupt-*</c> files adjacent to <paramref name="fileName"/>.</summary>
    /// <param name="fileName">The state file path.</param>
    /// <returns>The matching quarantined file paths.</returns>
    public IReadOnlyList<string> ListQuarantinedFiles(string fileName)
        => this._inner.ListQuarantinedFiles(fileName);
}
