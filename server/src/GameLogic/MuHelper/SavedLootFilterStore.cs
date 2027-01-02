// <copyright file="SavedLootFilterStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Persists up to <see cref="MaxFiltersPerCharacter"/> named loot-only filter presets per character
/// in <see cref="HnmoPlayerStateRowStoreRegistry"/>. A preset stores only the loot fields of
/// <see cref="DataModel.Entities.Character.MuHelperConfiguration"/>; hunting, skills, buffs, and potions are untouched.
/// </summary>
public static class SavedLootFilterStore
{
    /// <summary>Feature key registered in <c>HnmoStateOwnershipTests.SeasonState</c> and <c>LoginNameStates.WithoutLoginNames</c>.</summary>
    public const string FeatureKey = "autoplay.savedLootFilters";

    /// <summary>Maximum number of named loot filters allowed per character.</summary>
    public const int MaxFiltersPerCharacter = 10;

    /// <summary>Maximum trimmed character length of a saved filter name.</summary>
    public const int MaxFilterNameLength = 32;

    /// <summary>Maximum number of extra item names in a loot filter.</summary>
    public const int MaxExtraItems = 12;

    /// <summary>Maximum UTF-8 byte length of an extra item name (matches <see cref="MuHelperBlobCodec"/> slot limit).</summary>
    public const int MaxExtraItemNameBytes = 14;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Loads saved loot filters and the active filter name for <paramref name="characterId"/>.</summary>
    public static CharacterSavedLootFilters Load(Guid characterId, string? stateFilePath = null)
    {
        if (characterId == Guid.Empty)
        {
            return new CharacterSavedLootFilters();
        }

        try
        {
            var scopeId = BuildScopeId(characterId);
            var row = HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath)
                .LoadAll(FeatureKey)
                .FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
            if (row is null || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                return new CharacterSavedLootFilters();
            }

            var loaded = JsonSerializer.Deserialize<CharacterSavedLootFilters>(row.PayloadJson, JsonOptions);
            return loaded ?? new CharacterSavedLootFilters();
        }
        catch (Exception)
        {
            return new CharacterSavedLootFilters();
        }
    }

    /// <summary>Saves or updates a named loot filter for <paramref name="characterId"/>. Writes only when state actually changes.</summary>
    public static SavedLootFilterMutationResult SaveFilter(
        Guid characterId,
        string? name,
        SavedLootFilterFields fields,
        string? stateFilePath = null,
        DateTimeOffset? utcNow = null)
    {
        if (characterId == Guid.Empty)
        {
            return SavedLootFilterMutationResult.Fail("invalid_character", new CharacterSavedLootFilters());
        }

        var normalizedName = NormalizeFilterName(name);
        if (normalizedName is null)
        {
            return SavedLootFilterMutationResult.Fail("invalid_filter_name", Load(characterId, stateFilePath));
        }

        var normalizedFields = fields.Normalize();
        var state = Load(characterId, stateFilePath);
        var existingIndex = state.Filters.FindIndex(f => string.Equals(f.Name, normalizedName, StringComparison.OrdinalIgnoreCase));
        var now = utcNow ?? DateTimeOffset.UtcNow;

        if (existingIndex >= 0)
        {
            var existing = state.Filters[existingIndex];
            if (string.Equals(existing.Name, normalizedName, StringComparison.Ordinal)
                && existing.ToFields().ContentEquals(normalizedFields))
            {
                return SavedLootFilterMutationResult.Succeeded(changed: false, state, existing);
            }

            var updated = SavedLootFilterPreset.FromFields(normalizedName, normalizedFields, now);
            state.Filters[existingIndex] = updated;
            if (string.Equals(state.ActiveFilter, existing.Name, StringComparison.OrdinalIgnoreCase))
            {
                state.ActiveFilter = normalizedName;
            }

            SaveState(characterId, state, stateFilePath, now.UtcDateTime);
            return SavedLootFilterMutationResult.Succeeded(changed: true, state, updated);
        }

        if (state.Filters.Count >= MaxFiltersPerCharacter)
        {
            return SavedLootFilterMutationResult.Fail("max_filters_reached", state);
        }

        var created = SavedLootFilterPreset.FromFields(normalizedName, normalizedFields, now);
        state.Filters.Add(created);
        SaveState(characterId, state, stateFilePath, now.UtcDateTime);
        return SavedLootFilterMutationResult.Succeeded(changed: true, state, created);
    }

    /// <summary>Deletes a named loot filter for <paramref name="characterId"/>. Writes only when found.</summary>
    public static SavedLootFilterMutationResult DeleteFilter(
        Guid characterId,
        string? name,
        string? stateFilePath = null,
        DateTimeOffset? utcNow = null)
    {
        if (characterId == Guid.Empty)
        {
            return SavedLootFilterMutationResult.Fail("invalid_character", new CharacterSavedLootFilters());
        }

        var normalizedName = NormalizeFilterName(name);
        if (normalizedName is null)
        {
            return SavedLootFilterMutationResult.Fail("invalid_filter_name", Load(characterId, stateFilePath));
        }

        var state = Load(characterId, stateFilePath);
        var removed = state.Filters.RemoveAll(f => string.Equals(f.Name, normalizedName, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return SavedLootFilterMutationResult.Fail("filter_not_found", state);
        }

        if (string.Equals(state.ActiveFilter, normalizedName, StringComparison.OrdinalIgnoreCase))
        {
            state.ActiveFilter = string.Empty;
        }

        var now = utcNow ?? DateTimeOffset.UtcNow;
        SaveState(characterId, state, stateFilePath, now.UtcDateTime);
        return SavedLootFilterMutationResult.Succeeded(changed: true, state, preset: null);
    }

    /// <summary>Sets the active named loot filter for <paramref name="characterId"/>. Writes only when active selection changes.</summary>
    public static SavedLootFilterMutationResult SetActiveFilter(
        Guid characterId,
        string? name,
        string? stateFilePath = null,
        DateTimeOffset? utcNow = null)
    {
        if (characterId == Guid.Empty)
        {
            return SavedLootFilterMutationResult.Fail("invalid_character", new CharacterSavedLootFilters());
        }

        var trimmed = name?.Trim() ?? string.Empty;
        var state = Load(characterId, stateFilePath);
        var preset = state.Filters.FirstOrDefault(f => string.Equals(f.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
        {
            return SavedLootFilterMutationResult.Fail("filter_not_found", state);
        }

        if (string.Equals(state.ActiveFilter, preset.Name, StringComparison.Ordinal))
        {
            return SavedLootFilterMutationResult.Succeeded(changed: false, state, preset);
        }

        state.ActiveFilter = preset.Name;
        var now = utcNow ?? DateTimeOffset.UtcNow;
        SaveState(characterId, state, stateFilePath, now.UtcDateTime);
        return SavedLootFilterMutationResult.Succeeded(changed: true, state, preset);
    }

    /// <summary>Trims and validates a loot filter name (1..32 chars, no control characters).</summary>
    public static string? NormalizeFilterName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxFilterNameLength)
        {
            return null;
        }

        return trimmed.Any(char.IsControl) ? null : trimmed;
    }

    private static string BuildScopeId(Guid characterId)
        => $"{HnmoSeasonInstance.Current}:{characterId:N}";

    private static void SaveState(Guid characterId, CharacterSavedLootFilters state, string? stateFilePath, DateTime utcNow)
    {
        var scopeId = BuildScopeId(characterId);
        var json = JsonSerializer.Serialize(state, JsonOptions);
        HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath)
            .UpsertBatch([new HnmoFeatureRow(FeatureKey, scopeId, json, utcNow)], []);
    }
}

/// <summary>Stored per-character saved loot filters payload.</summary>
public sealed class CharacterSavedLootFilters
{
    /// <summary>Gets or sets the name of the currently active saved filter, or empty string.</summary>
    [JsonPropertyName("activeFilter")]
    public string ActiveFilter { get; set; } = string.Empty;

    /// <summary>Gets or sets saved named loot filters (at most 10).</summary>
    [JsonPropertyName("filters")]
    public List<SavedLootFilterPreset> Filters { get; set; } = [];
}

/// <summary>One named loot-only filter preset.</summary>
public sealed class SavedLootFilterPreset
{
    /// <summary>Gets or sets the filter name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets pickup radius (0..8).</summary>
    [JsonPropertyName("obtainRange")]
    public int ObtainRange { get; set; } = 8;

    /// <summary>Gets or sets a value indicating whether to pick all items.</summary>
    [JsonPropertyName("pickAllItems")]
    public bool PickAllItems { get; set; }

    /// <summary>Gets or sets a value indicating whether to pick selected item types only.</summary>
    [JsonPropertyName("pickSelectItems")]
    public bool PickSelectItems { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick jewels.</summary>
    [JsonPropertyName("pickJewel")]
    public bool PickJewel { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick ancient set items.</summary>
    [JsonPropertyName("pickAncient")]
    public bool PickAncient { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick excellent items.</summary>
    [JsonPropertyName("pickExcellent")]
    public bool PickExcellent { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick Zen.</summary>
    [JsonPropertyName("pickZen")]
    public bool PickZen { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick extra named items.</summary>
    [JsonPropertyName("pickExtraItems")]
    public bool PickExtraItems { get; set; }

    /// <summary>Gets or sets extra item names (up to 12).</summary>
    [JsonPropertyName("extraItemNames")]
    public List<string> ExtraItemNames { get; set; } = [];

    /// <summary>Gets or sets the UTC timestamp of the last modification.</summary>
    [JsonPropertyName("updatedUtc")]
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Extracts the pure loot fields from this preset.</summary>
    public SavedLootFilterFields ToFields() => new(
        this.ObtainRange,
        this.PickAllItems,
        this.PickSelectItems,
        this.PickJewel,
        this.PickAncient,
        this.PickExcellent,
        this.PickZen,
        this.PickExtraItems,
        this.ExtraItemNames ?? []);

    /// <summary>Builds a preset from normalized loot fields.</summary>
    public static SavedLootFilterPreset FromFields(string name, SavedLootFilterFields fields, DateTimeOffset updatedUtc)
    {
        var n = fields.Normalize();
        return new SavedLootFilterPreset
        {
            Name = name,
            ObtainRange = n.ObtainRange,
            PickAllItems = n.PickAllItems,
            PickSelectItems = n.PickSelectItems,
            PickJewel = n.PickJewel,
            PickAncient = n.PickAncient,
            PickExcellent = n.PickExcellent,
            PickZen = n.PickZen,
            PickExtraItems = n.PickExtraItems,
            ExtraItemNames = n.ExtraItemNames.ToList(),
            UpdatedUtc = updatedUtc,
        };
    }
}

/// <summary>Value object containing only the loot portion of <c>MuHelperConfiguration</c>.</summary>
public sealed record SavedLootFilterFields(
    int ObtainRange,
    bool PickAllItems,
    bool PickSelectItems,
    bool PickJewel,
    bool PickAncient,
    bool PickExcellent,
    bool PickZen,
    bool PickExtraItems,
    IReadOnlyList<string> ExtraItemNames)
{
    /// <summary>Clamps ranges, resolves mutually exclusive PickAll/PickSelect flags, and trims extra item names.</summary>
    public SavedLootFilterFields Normalize()
    {
        var obtainRange = Math.Clamp(this.ObtainRange, 0, 8);
        var pickAll = this.PickAllItems;
        var pickSelect = !pickAll && this.PickSelectItems;
        var items = (this.ExtraItemNames ?? [])
            .Select(s => s?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0 && !s.Any(char.IsControl))
            .Select(s => TruncateToUtf8Bytes(s, SavedLootFilterStore.MaxExtraItemNameBytes))
            .Where(s => s.Length > 0)
            .Take(SavedLootFilterStore.MaxExtraItems)
            .ToList();

        return new SavedLootFilterFields(
            obtainRange,
            pickAll,
            pickSelect,
            this.PickJewel,
            this.PickAncient,
            this.PickExcellent,
            this.PickZen,
            this.PickExtraItems,
            items);
    }

    /// <summary>Returns <see langword="true"/> if both normalized loot configurations are identical.</summary>
    public bool ContentEquals(SavedLootFilterFields other)
    {
        var a = this.Normalize();
        var b = other.Normalize();
        return a.ObtainRange == b.ObtainRange
            && a.PickAllItems == b.PickAllItems
            && a.PickSelectItems == b.PickSelectItems
            && a.PickJewel == b.PickJewel
            && a.PickAncient == b.PickAncient
            && a.PickExcellent == b.PickExcellent
            && a.PickZen == b.PickZen
            && a.PickExtraItems == b.PickExtraItems
            && a.ExtraItemNames.SequenceEqual(b.ExtraItemNames, StringComparer.Ordinal);
    }

    private static string TruncateToUtf8Bytes(string value, int maxBytes)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(value) <= maxBytes)
        {
            return value;
        }

        var sb = new System.Text.StringBuilder(value.Length);
        var bytes = 0;
        Span<byte> buf = stackalloc byte[4];
        foreach (var rune in value.EnumerateRunes())
        {
            var len = rune.EncodeToUtf8(buf);
            if (bytes + len > maxBytes)
            {
                break;
            }

            sb.Append(rune.ToString());
            bytes += len;
        }

        return sb.ToString();
    }
}

/// <summary>Outcome of a <see cref="SavedLootFilterStore"/> mutation.</summary>
public sealed record SavedLootFilterMutationResult(
    bool Ok,
    string ErrorCode,
    bool Changed,
    CharacterSavedLootFilters State,
    SavedLootFilterPreset? Preset)
{
    /// <summary>Creates a successful mutation result.</summary>
    public static SavedLootFilterMutationResult Succeeded(bool changed, CharacterSavedLootFilters state, SavedLootFilterPreset? preset)
        => new(true, string.Empty, changed, state, preset);

    /// <summary>Creates a failed mutation result.</summary>
    public static SavedLootFilterMutationResult Fail(string errorCode, CharacterSavedLootFilters state)
        => new(false, errorCode, false, state, null);
}
