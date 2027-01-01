// <copyright file="CustomRankStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CustomRanks;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using HNMO.Persistence;

/// <summary>
/// Thread-safe store persisting player-selected custom titles and admin-granted achievement keys
/// via <see cref="HnmoPlayerStateRowStoreRegistry"/> and <see cref="HnmoStateStore"/>.
/// </summary>
public sealed class CustomRankStore
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "customRanks";

    /// <summary>Row feature key inside <see cref="IHnmoPlayerStateRowBackend"/>.</summary>
    public const string FeatureCharacters = "customRanks.character";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, CustomRankStore> Shared = new(StringComparer.Ordinal);

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private readonly IHnmoPlayerStateRowBackend _rowBackend;
    private readonly HnmoFeatureRowSync<CustomRankCharacterRecord> _charSync = new();
    private readonly CustomRankStoreData _data;

    /// <summary>Initializes a new instance of the <see cref="CustomRankStore"/> class.</summary>
    /// <param name="filePath">Optional state file key or path; null uses in-memory only.</param>
    public CustomRankStore(string? filePath = null)
    {
        this._stateStore = HnmoStateStore.Open(filePath, SectionKey);
        this._rowBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._stateStore?.FilePath);
        this._data = this.Load();
    }

    /// <summary>Opens or returns the singleton store for the given file name or path.</summary>
    /// <param name="fileName">Configured state file path or name.</param>
    /// <returns>The store instance.</returns>
    public static CustomRankStore Open(string? fileName)
    {
        var key = string.IsNullOrWhiteSpace(fileName) ? string.Empty : fileName.Trim();
        var resolved = key.Length == 0
            ? string.Empty
            : (HnmoStateStore.ResolveStateFilePath(key) ?? Path.GetFullPath(key, AppContext.BaseDirectory));
        return Shared.GetOrAdd(resolved, p => new CustomRankStore(p.Length == 0 ? null : p));
    }

    /// <summary>Gets a snapshot copy of a character's record if present.</summary>
    /// <param name="characterName">The character name.</param>
    /// <returns>A cloned record or <c>null</c>.</returns>
    public CustomRankCharacterRecord? GetCharacter(string characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return null;
        }

        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var key = NormalizeKey(characterName);
            return this._data.Characters.TryGetValue(key, out var record) ? Clone(record) : null;
        }
    }

    /// <summary>Saves a character's preferred rank tier identifier.</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="selectedRankId">The tier identifier, or empty for auto.</param>
    public void SetSelection(string characterName, string selectedRankId)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return;
        }

        var display = characterName.Trim();
        var key = NormalizeKey(display);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var record = this.GetOrCreateMutable(key, display);
            record.SelectedRankId = selectedRankId.Trim();
            this.SaveKeyLocked(key);
        }
    }

    /// <summary>Sanitizes a title/badge/achievement key: rejects empty, oversized (&gt;64), control chars, HTML brackets, and quotes.</summary>
    /// <param name="raw">Raw input key.</param>
    /// <returns>The trimmed valid key, or <c>null</c> when invalid.</returns>
    public static string? SanitizeKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length is 0 or > 64)
        {
            return null;
        }

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch) || ch is '<' or '>' or '"' or '\'')
            {
                return null;
            }
        }

        return trimmed;
    }

    /// <summary>Grants an achievement key to a character.</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="achievementKey">The achievement key.</param>
    /// <returns><c>true</c> if added; <c>false</c> if invalid or already held.</returns>
    public bool GrantAchievement(string characterName, string achievementKey)
    {
        var trimmedAch = SanitizeKey(achievementKey);
        if (string.IsNullOrWhiteSpace(characterName) || trimmedAch is null)
        {
            return false;
        }

        var display = characterName.Trim();
        var key = NormalizeKey(display);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var record = this.GetOrCreateMutable(key, display);
            if (record.AchievementKeys.Any(k => string.Equals(k, trimmedAch, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            record.AchievementKeys.Add(trimmedAch);
            this.SaveKeyLocked(key);
            return true;
        }
    }

    /// <summary>Revokes an achievement key from a character (and clears <c>SelectedRankId</c> if it matched).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="achievementKey">The achievement key.</param>
    /// <returns><c>true</c> if removed.</returns>
    public bool RevokeAchievement(string characterName, string achievementKey)
    {
        var trimmedAch = SanitizeKey(achievementKey);
        if (string.IsNullOrWhiteSpace(characterName) || trimmedAch is null)
        {
            return false;
        }

        var key = NormalizeKey(characterName);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (!this._data.Characters.TryGetValue(key, out var record))
            {
                return false;
            }

            var removed = record.AchievementKeys.RemoveAll(k => string.Equals(k, trimmedAch, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed && string.Equals(record.SelectedRankId, trimmedAch, StringComparison.OrdinalIgnoreCase))
            {
                record.SelectedRankId = string.Empty;
            }

            if (removed)
            {
                this.SaveKeyLocked(key);
            }

            return removed;
        }
    }

    /// <summary>
    /// Moves a character's titles/badges to <paramref name="newCharacterName"/> when renamed and removes the old key,
    /// so a future character created with the old name never inherits them (N74).
    /// </summary>
    /// <param name="oldCharacterName">The former character name.</param>
    /// <param name="newCharacterName">The new character name.</param>
    /// <returns><c>true</c> if an entry was moved.</returns>
    public bool RenameCharacter(string oldCharacterName, string newCharacterName)
    {
        if (string.IsNullOrWhiteSpace(oldCharacterName) || string.IsNullOrWhiteSpace(newCharacterName))
        {
            return false;
        }

        var oldKey = NormalizeKey(oldCharacterName);
        var newDisplay = newCharacterName.Trim();
        var newKey = NormalizeKey(newDisplay);
        if (oldKey == newKey)
        {
            return false;
        }

        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (!this._data.Characters.Remove(oldKey, out var record))
            {
                return false;
            }

            record.CharacterName = newDisplay;
            this._data.Characters[newKey] = record;
            this._charSync.MarkDirty(oldKey);
            this._charSync.MarkDirty(newKey);
            if (this._stateStore is not null)
            {
                this._charSync.SaveChanges(this._rowBackend, FeatureCharacters, this._data.Characters, JsonOptions, useDirtySetOnly: true);
            }

            return true;
        }
    }

    /// <summary>
    /// Removes a deleted character's titles/badges so a future character created with the same name never inherits them (N74).
    /// </summary>
    /// <param name="characterName">The deleted character name.</param>
    /// <returns><c>true</c> if an entry was removed.</returns>
    public bool DeleteCharacter(string characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return false;
        }

        var key = NormalizeKey(characterName);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (!this._data.Characters.Remove(key))
            {
                return false;
            }

            this.SaveKeyLocked(key);
            return true;
        }
    }

    /// <summary>Returns all character records currently carrying granted achievement keys.</summary>
    /// <returns>Sorted character records.</returns>
    public IReadOnlyList<CustomRankCharacterRecord> ListAchievementHolders()
    {
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._data.Characters.Values
                .Where(r => r.AchievementKeys.Count > 0)
                .OrderBy(r => r.CharacterName, StringComparer.OrdinalIgnoreCase)
                .Select(Clone)
                .ToList();
        }
    }

    private static string NormalizeKey(string characterName) => characterName.Trim().ToLowerInvariant();

    private static CustomRankCharacterRecord Clone(CustomRankCharacterRecord source) => new()
    {
        CharacterName = source.CharacterName,
        SelectedRankId = source.SelectedRankId,
        AchievementKeys = [.. source.AchievementKeys],
    };

    private CustomRankCharacterRecord GetOrCreateMutable(string key, string displayName)
    {
        if (!this._data.Characters.TryGetValue(key, out var record))
        {
            record = new CustomRankCharacterRecord { CharacterName = displayName };
            this._data.Characters[key] = record;
        }

        return record;
    }

    private void SaveKeyLocked(string key)
    {
        if (this._stateStore is null)
        {
            return;
        }

        this._charSync.MarkDirty(key);
        this._charSync.SaveChanges(this._rowBackend, FeatureCharacters, this._data.Characters, JsonOptions, useDirtySetOnly: true);
    }

    private CustomRankStoreData Load()
    {
        if (this._stateStore is null)
        {
            return new CustomRankStoreData();
        }

        var data = this._stateStore.ReadSection<CustomRankStoreData>(SectionKey, JsonOptions) ?? new CustomRankStoreData();
        data.Characters = new Dictionary<string, CustomRankCharacterRecord>(data.Characters, StringComparer.OrdinalIgnoreCase);
        if (this._charSync.LoadOrMigrate(this._rowBackend, FeatureCharacters, data.Characters, JsonOptions))
        {
            this._stateStore.WriteSectionAfterMove(SectionKey, new CustomRankStoreData(), JsonOptions);
        }

        return data;
    }
}
