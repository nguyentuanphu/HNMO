// <copyright file="FilePendingItemOriginOutbox.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.IO;
using System.Text.Json;
using System.Threading;

/// <summary>Atomic file-backed <see cref="IPendingItemOriginOutbox"/> storing pending origin batches across restarts.</summary>
/// <param name="filePath">Path to the durable JSON outbox file.</param>
public sealed class FilePendingItemOriginOutbox(string filePath) : IPendingItemOriginOutbox
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <inheritdoc />
    public async Task StageAsync(Guid batchId, IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(origins);
        if (origins.Count == 0)
        {
            return;
        }

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await this.ReadAllUnsafeAsync(cancellationToken).ConfigureAwait(false);
            entries[batchId] = [.. origins];
            await this.WriteAllUnsafeAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task RemoveAsync(Guid batchId, CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await this.ReadAllUnsafeAsync(cancellationToken).ConfigureAwait(false);
            if (entries.Remove(batchId))
            {
                await this.WriteAllUnsafeAsync(entries, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(Guid BatchId, IReadOnlyList<ItemOriginRecord> Origins)>> ListPendingAsync(CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await this.ReadAllUnsafeAsync(cancellationToken).ConfigureAwait(false);
            return [.. entries.Select(x => (x.Key, (IReadOnlyList<ItemOriginRecord>)x.Value))];
        }
        finally
        {
            this._gate.Release();
        }
    }

    private async Task<Dictionary<Guid, List<ItemOriginRecord>>> ReadAllUnsafeAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        var json = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<Dictionary<Guid, List<ItemOriginRecord>>>(json) ?? [];
    }

    private async Task WriteAllUnsafeAsync(Dictionary<Guid, List<ItemOriginRecord>> entries, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            var json = JsonSerializer.Serialize(entries);
            await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            throw;
        }
    }
}
