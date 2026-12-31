// <copyright file="DifficultyChanges.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.PlugIns;

/// <summary>Works out what a difficulty preset changes, and what brings the state before it back. Writes nothing.</summary>
internal static class DifficultyChanges
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Works out what a preset changes.</summary>
    /// <param name="preset">The preset.</param>
    /// <param name="game">The game configuration.</param>
    /// <param name="difficulty">The stored difficulty.</param>
    /// <param name="resets">The stored reset options; <c>null</c>, when there are none.</param>
    /// <param name="references">Reads and writes what the settings point to.</param>
    /// <returns>The preview.</returns>
    public static DifficultyPreview Apply(DifficultyPreset preset, GameConfiguration game, PlugInConfiguration difficulty, PlugInConfiguration? resets, ReferenceHandler? references)
    {
        var before = Read(difficulty, references);
        var stored = StoredResets(resets, game, references);
        var tiers = new List<ResetTierChange>();
        foreach (var (node, tier) in TiersOf(stored))
        {
            var (level, zen) = preset.ResetAt(tier.FromResets);
            level = Math.Max(level, tier.FromLevel);
            level = game.MaximumLevel > 0 ? Math.Min(level, game.MaximumLevel) : level;

            // A price which grows with each reset is a rule of the host: another base would make it enormous.
            zen = tier.ZenTimesResetNumber ? tier.Zen : zen;
            if ((level, zen) == (tier.RequiredLevel, tier.Zen))
            {
                continue;
            }

            tiers.Add(new ResetTierChange
            {
                FromResets = tier.FromResets,
                ToResets = tier.ToResets,
                FromLevel = tier.FromLevel,
                OldLevel = tier.RequiredLevel,
                NewLevel = level,
                OldZen = tier.Zen,
                NewZen = zen,
            });
            Write(node, level, zen);
        }

        var after = new DifficultyConfiguration
        {
            Preset = preset.Id,
            ExperiencePercent = preset.Experience,
            ItemDropPercent = preset.Items,
            JewelDropPercent = preset.Jewels,
            ZenDropPercent = preset.Zen,
            EventZenPercent = preset.EventZen,
            BossZenPercent = preset.BossZen,
            UpgradePercents = [.. preset.Upgrades],
            Previous = SnapshotOf(before, difficulty.IsActive, tiers),
        };
        if (difficulty.IsActive && tiers.Count == 0 && AreSameFactors(before, after))
        {
            return new DifficultyPreview(before, true, before, true, [], [], resets is not { IsActive: true }, 0);
        }

        return Create(before, after, true, difficulty, resets, stored, tiers, 0, references);
    }

    /// <summary>Works out what brings back the state before the last preset.</summary>
    /// <param name="game">The game configuration.</param>
    /// <param name="difficulty">The stored difficulty.</param>
    /// <param name="resets">The stored reset options; <c>null</c>, when there are none.</param>
    /// <param name="references">Reads and writes what the settings point to.</param>
    /// <returns>The preview; <c>null</c>, when there is nothing to go back to.</returns>
    public static DifficultyPreview? Revert(GameConfiguration game, PlugInConfiguration difficulty, PlugInConfiguration? resets, ReferenceHandler? references)
    {
        var before = Read(difficulty, references);
        if (before.Previous is not { } previous)
        {
            return null;
        }

        var stored = StoredResets(resets, game, references);
        var now = TiersOf(stored);
        var tiers = new List<ResetTierChange>();
        foreach (var change in previous.ResetTiers)
        {
            // Only what still is as the preset has set it: what the host has changed since stays.
            if (now.FirstOrDefault(entry => change.IsOf(entry.Tier) && (entry.Tier.RequiredLevel, entry.Tier.Zen) == (change.NewLevel, change.NewZen)) is not { Node: { } node })
            {
                continue;
            }

            tiers.Add(new ResetTierChange
            {
                FromResets = change.FromResets,
                ToResets = change.ToResets,
                FromLevel = change.FromLevel,
                OldLevel = change.NewLevel,
                NewLevel = change.OldLevel,
                OldZen = change.NewZen,
                NewZen = change.OldZen,
            });
            Write(node, change.OldLevel, change.OldZen);
        }

        var preset = DifficultyPreset.All.FirstOrDefault(p => string.Equals(p.Id, before.Preset, StringComparison.Ordinal));
        var keptRates = new List<string>();
        int PickRate(string key, int currentVal, int? presetVal, int previousVal)
        {
            if (presetVal is { } pVal && currentVal != pVal)
            {
                keptRates.Add(key);
                return currentVal;
            }

            return previousVal;
        }

        var upgrades = new int[DifficultyPlugIn.UpgradeLevels];
        for (var i = 0; i < upgrades.Length; i++)
        {
            var cur = before.UpgradePercents.ElementAtOrDefault(i) is > 0 and var c ? c : 100;
            var prev = previous.UpgradePercents.ElementAtOrDefault(i) is > 0 and var p ? p : 100;
            var pVal = preset is not null && i < preset.Upgrades.Count ? preset.Upgrades[i] : (int?)null;
            upgrades[i] = PickRate($"upgrade+{DifficultyPlugIn.FirstUpgradeLevel + i}", cur, pVal, prev);
        }

        var after = new DifficultyConfiguration
        {
            Preset = previous.Preset,
            ExperiencePercent = PickRate("experience", before.ExperiencePercent, preset?.Experience, previous.ExperiencePercent),
            ItemDropPercent = PickRate("items", before.ItemDropPercent, preset?.Items, previous.ItemDropPercent),
            JewelDropPercent = PickRate("jewels", before.JewelDropPercent, preset?.Jewels, previous.JewelDropPercent),
            ZenDropPercent = PickRate("zen", before.ZenDropPercent, preset?.Zen, previous.ZenDropPercent),
            EventZenPercent = PickRate("eventZen", before.EventZenPercent, preset?.EventZen, previous.EventZenPercent),
            BossZenPercent = PickRate("bossZen", before.BossZenPercent, preset?.BossZen, previous.BossZenPercent),
            UpgradePercents = [.. upgrades],
        };
        return Create(before, after, previous.IsActive, difficulty, resets, stored, tiers, previous.ResetTiers.Count - tiers.Count, references, keptRates);
    }

    /// <summary>Reads the stored difficulty.</summary>
    /// <param name="stored">The stored row.</param>
    /// <param name="references">Reads what the settings point to.</param>
    /// <returns>The difficulty.</returns>
    public static DifficultyConfiguration Read(PlugInConfiguration stored, ReferenceHandler? references)
        => stored.GetConfiguration<DifficultyConfiguration>(references) ?? new DifficultyConfiguration();

    private static DifficultyPreview Create(
        DifficultyConfiguration before,
        DifficultyConfiguration after,
        bool isActiveAfter,
        PlugInConfiguration difficulty,
        PlugInConfiguration? resets,
        JsonObject? storedResets,
        List<ResetTierChange> tiers,
        int keptTiers,
        ReferenceHandler? references,
        IReadOnlyList<string>? keptRateKeys = null)
    {
        var written = new PlugInConfiguration();
        written.SetConfiguration(after, references);

        // The difficulty first: it holds what brings the reset tiers back, should the second one fail.
        var changes = new List<PanelPlugInChange>
        {
            new(difficulty.TypeId, new PanelPlugInState(difficulty.IsActive, difficulty.CustomConfiguration), new PanelPlugInState(isActiveAfter, written.CustomConfiguration)),
        };
        if (tiers.Count > 0 && resets is not null && storedResets is not null)
        {
            changes.Add(new(resets.TypeId, new PanelPlugInState(resets.IsActive, resets.CustomConfiguration), new PanelPlugInState(resets.IsActive, storedResets.ToJsonString(Indented))));
        }

        return new DifficultyPreview(before, difficulty.IsActive, after, isActiveAfter, changes, tiers, resets is not { IsActive: true }, keptTiers, keptRateKeys);
    }

    private static DifficultySnapshot SnapshotOf(DifficultyConfiguration settings, bool isActive, List<ResetTierChange> tiers) => new()
    {
        IsActive = isActive,
        Preset = settings.Preset,
        ExperiencePercent = settings.ExperiencePercent,
        ItemDropPercent = settings.ItemDropPercent,
        JewelDropPercent = settings.JewelDropPercent,
        ZenDropPercent = settings.ZenDropPercent,
        EventZenPercent = settings.EventZenPercent,
        BossZenPercent = settings.BossZenPercent,
        UpgradePercents = [.. settings.UpgradePercents],
        ResetTiers = tiers,
    };

    private static bool AreSameFactors(DifficultyConfiguration one, DifficultyConfiguration other)
        => (one.Preset, one.ExperiencePercent, one.ItemDropPercent, one.JewelDropPercent, one.ZenDropPercent, one.EventZenPercent, one.BossZenPercent)
            == (other.Preset, other.ExperiencePercent, other.ItemDropPercent, other.JewelDropPercent, other.ZenDropPercent, other.EventZenPercent, other.BossZenPercent)
            && one.UpgradePercents.SequenceEqual(other.UpgradePercents);

    // The stored text itself is changed, so that everything else in it stays, also what this version doesn't know.
    private static JsonObject? StoredResets(PlugInConfiguration? resets, GameConfiguration game, ReferenceHandler? references)
    {
        if (resets is null)
        {
            return null;
        }

        var text = string.IsNullOrWhiteSpace(resets.CustomConfiguration)
            ? PlugInDefaults.Create(typeof(ResetOptionsPlugIn), game, null, references)
            : resets.CustomConfiguration;
        try
        {
            if ((text is null ? null : JsonNode.Parse(text)) is not JsonObject stored)
            {
                return null;
            }

            if (!stored.ContainsKey(nameof(ResetOptionsConfiguration.Tiers)))
            {
                // Not stored yet: the game uses the ones of the program.
                stored[nameof(ResetOptionsConfiguration.Tiers)] = JsonSerializer.SerializeToNode(ResetOptionsConfiguration.DefaultTiers());
            }

            return stored;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<(JsonObject Node, ResetTier Tier)> TiersOf(JsonObject? stored)
    {
        var tiers = stored?[nameof(ResetOptionsConfiguration.Tiers)];
        var entries = tiers as JsonArray ?? (tiers as JsonObject)?["$values"] as JsonArray;
        return (entries ?? []).OfType<JsonObject>().Select(node => (node, ReadTier(node))).ToList();
    }

    // Only the numbers which matter here: the lists in a stored tier have another form when they were written with references.
    private static ResetTier ReadTier(JsonObject node)
    {
        var standard = new ResetTier();
        return new ResetTier
        {
            FromResets = Get(nameof(ResetTier.FromResets), standard.FromResets),
            ToResets = Get(nameof(ResetTier.ToResets), standard.ToResets),
            FromLevel = Get(nameof(ResetTier.FromLevel), standard.FromLevel),
            RequiredLevel = Get(nameof(ResetTier.RequiredLevel), standard.RequiredLevel),
            Zen = Get(nameof(ResetTier.Zen), standard.Zen),
            ZenTimesResetNumber = Get(nameof(ResetTier.ZenTimesResetNumber), standard.ZenTimesResetNumber),
        };

        T Get<T>(string name, T missing) => node[name] is JsonValue value && value.TryGetValue<T>(out var found) ? found : missing;
    }

    private static void Write(JsonObject tier, int level, int zen)
    {
        tier[nameof(ResetTier.RequiredLevel)] = level;
        tier[nameof(ResetTier.Zen)] = zen;
    }
}
