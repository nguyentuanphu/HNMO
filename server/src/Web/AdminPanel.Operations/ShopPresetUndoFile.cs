// <copyright file="ShopPresetUndoFile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;

/// <summary>
/// Keeps the item levels from before the shop presets in the save folder, one file per season, so they can still be put
/// back after a restart.
/// </summary>
/// <param name="path">The file; <c>null</c> for the one of this season in the save folder.</param>
public sealed class ShopPresetUndoFile(string? path = null)
{
    private readonly string _path = path ?? Path.Combine(
        Path.GetDirectoryName(HnmoStateStore.ResolveStateFilePath(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName))!)!,
        $"hnmo-shop-preset-undo-{HnmoSeasonInstance.Current}.json");

    /// <summary>Reads the levels.</summary>
    /// <returns>The items, with the level from before the presets and the one a preset gave them; empty when there are none.</returns>
    /// <exception cref="IOException">The file is there but can't be read.</exception>
    /// <exception cref="JsonException">The file is damaged.</exception>
    public IReadOnlyList<ShopPresetLevel> Read() =>
        File.Exists(this._path) ? JsonSerializer.Deserialize<List<ShopPresetLevel>>(File.ReadAllText(this._path)) ?? [] : [];

    /// <summary>
    /// Writes the levels next to the present file. They count only after <see cref="Prepared.Commit"/>, when the shops
    /// are saved; without it the present file stays.
    /// </summary>
    /// <param name="levels">The levels; none removes the file.</param>
    /// <returns>The prepared change.</returns>
    public Prepared Prepare(IReadOnlyList<ShopPresetLevel> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        Directory.CreateDirectory(Path.GetDirectoryName(this._path)!);
        var temporary = $"{this._path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(levels));
        return new Prepared(temporary, this._path);
    }

    /// <summary>A change which isn't in effect yet.</summary>
    public sealed class Prepared : IDisposable
    {
        private readonly string _temporary;
        private readonly string _path;

        internal Prepared(string temporary, string path)
        {
            this._temporary = temporary;
            this._path = path;
        }

        /// <summary>Puts the change in effect.</summary>
        public void Commit() => File.Move(this._temporary, this._path, overwrite: true);

        /// <inheritdoc />
        public void Dispose() => File.Delete(this._temporary);
    }
}
