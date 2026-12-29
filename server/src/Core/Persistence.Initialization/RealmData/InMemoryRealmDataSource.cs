// <copyright file="InMemoryRealmDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

/// <summary>In-memory <see cref="IRealmDataSource"/> test double serving synthetic realm assets without touching disk or <c>HNMO_GAME_DATA</c>.</summary>
public sealed class InMemoryRealmDataSource : IRealmDataSource
{
    private readonly IRealmDataManifest _manifest;
    private readonly Dictionary<string, byte[]> _assets;

    /// <summary>Initializes a new instance of the <see cref="InMemoryRealmDataSource"/> class.</summary>
    /// <param name="manifest">The realm data manifest.</param>
    /// <param name="assets">Optional map of bundle-relative asset paths to raw byte payloads.</param>
    public InMemoryRealmDataSource(IRealmDataManifest manifest, IReadOnlyDictionary<string, byte[]>? assets = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        this._manifest = manifest;
        this._assets = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        if (assets is not null)
        {
            foreach (var (path, data) in assets)
            {
                if (!RealmDataValidator.IsSafeRelativePath(path))
                {
                    throw new ArgumentException($"Asset path '{path}' must be a safe relative path.", nameof(assets));
                }

                ArgumentNullException.ThrowIfNull(data);
                var normalized = NormalizeKey(path);
                if (!this._assets.TryAdd(normalized, [.. data]))
                {
                    throw new ArgumentException($"Asset path '{path}' duplicates an existing entry.", nameof(assets));
                }
            }
        }
    }

    /// <inheritdoc />
    public IRealmDataManifest GetManifest() => this._manifest;

    /// <inheritdoc />
    public bool Exists(string relativePath)
        => RealmDataValidator.IsSafeRelativePath(relativePath) && this._assets.ContainsKey(NormalizeKey(relativePath));

    /// <inheritdoc />
    public byte[]? ReadAsset(string relativePath)
        => RealmDataValidator.IsSafeRelativePath(relativePath) && this._assets.TryGetValue(NormalizeKey(relativePath), out var data)
            ? [.. data]
            : null;

    private static string NormalizeKey(string path) => path.Replace('\\', '/');
}
