// <copyright file="ActivityItemSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Compact serializable snapshot of an item before or after an activity event.</summary>
public sealed record ActivityItemSnapshot
{
    /// <summary>Maximum number of item snapshots kept per side (before or after) on a single event.</summary>
    public const int MaxPerSnapshot = 64;

    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi");

    /// <summary>Gets the permanent item origin serial, if assigned.</summary>
    public Guid Serial { get; init; }

    /// <summary>Gets the item group.</summary>
    public byte Group { get; init; }

    /// <summary>Gets the item number within its group.</summary>
    public short Number { get; init; }

    /// <summary>Gets the item upgrade level.</summary>
    public byte Level { get; init; }

    /// <summary>Gets the stack quantity.</summary>
    public int Quantity { get; init; }

    /// <summary>Gets the durability value.</summary>
    public float Durability { get; init; }

    /// <summary>Gets the socket count/slots snapshot.</summary>
    public IReadOnlyList<byte> Sockets { get; init; } = [];

    /// <summary>Gets a value indicating whether the item has a skill.</summary>
    public bool HasSkill { get; init; }

    /// <summary>Gets a value indicating whether the item has luck.</summary>
    public bool HasLuck { get; init; }

    /// <summary>Gets the extra option level.</summary>
    public byte OptionLevel { get; init; }

    /// <summary>Gets the English item name.</summary>
    public string NameEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese item name when a Vietnamese translation exists.</summary>
    public string NameVi { get; init; } = string.Empty;

    /// <summary>Gets the excellent option names.</summary>
    public IReadOnlyList<string> ExcellentOptions { get; init; } = [];

    /// <summary>Gets the optional ancient set name.</summary>
    public string? AncientSetName { get; init; }

    /// <summary>Gets the optional Jewel of Harmony option description.</summary>
    public string? HarmonyOption { get; init; }

    /// <summary>Gets a value indicating whether the item has a Jewel of Guardian option.</summary>
    public bool HasGuardianOption { get; init; }

    /// <summary>Gets the socket option descriptions.</summary>
    public IReadOnlyList<string> SocketOptions { get; init; } = [];

    /// <summary>Gets the qualified character class requirement codes.</summary>
    public IReadOnlyList<string> ClassCodes { get; init; } = [];

    /// <summary>Gets the sorted option descriptions.</summary>
    public IReadOnlyList<string> SortedOptions { get; init; } = [];

    /// <summary>Gets the human-readable item description.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the item carries an excellent option.</summary>
    public bool IsExcellent { get; init; }

    /// <summary>Gets a value indicating whether the item belongs to an ancient set.</summary>
    public bool IsAncient { get; init; }

    /// <summary>Creates a snapshot from a live <see cref="Item"/> entity.</summary>
    /// <param name="item">The item to snapshot.</param>
    /// <param name="culture">Optional culture for localized description.</param>
    /// <returns>The item snapshot.</returns>
    public static ActivityItemSnapshot FromItem(Item item, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var def = item.Definition;
        var nameEn = ResolveLocalizedLevelName(def, item.Level, EnglishCulture, fallbackToNeutral: true);
        var nameVi = ResolveLocalizedLevelName(def, item.Level, VietnameseCulture, fallbackToNeutral: false);
        var baseName = def is null
            ? string.Empty
            : (culture is not null ? def.Name.GetTranslation(culture) : null) ?? def.Name.ValueInNeutralLanguage;

        var optionLinks = item.ItemOptions ?? [];
        var options = optionLinks
            .Select(FormatOption)
            .OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var excellentOptions = optionLinks
            .Where(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent)
            .Select(FormatOption)
            .OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var hasLuck = optionLinks.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Luck);
        var optionLevel = (byte)Math.Clamp(
            optionLinks
                .Where(o => o.ItemOption?.OptionType == ItemOptionTypes.Option)
                .Select(o => o.Level)
                .DefaultIfEmpty(0)
                .Max(),
            0,
            byte.MaxValue);

        var harmonyOption = optionLinks
            .Where(o => o.ItemOption?.OptionType == ItemOptionTypes.HarmonyOption)
            .Select(FormatOption)
            .FirstOrDefault();

        var hasGuardianOption = optionLinks.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.GuardianOption);

        var socketLinks = item.SocketCount > 0
            ? optionLinks
                .Where(o => o.ItemOption?.OptionType == ItemOptionTypes.SocketOption)
                .OrderBy(o => o.Index)
                .ToArray()
            : [];

        var sockets = socketLinks.Select(o => (byte)Math.Clamp(o.Level, 0, byte.MaxValue)).ToArray();
        var socketOptions = socketLinks.Select(FormatOption).ToArray();

        var isExcellent = excellentOptions.Length > 0;
        var setGroups = item.ItemSetGroups ?? [];
        var ancientSetName = setGroups
            .Select(s => s.ItemSetGroup?.Name.ValueInNeutralLanguage)
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        var isAncient = setGroups.Count > 0
            || optionLinks.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.AncientOption);

        var classCodes = def?.QualifiedCharacters is { Count: > 0 } qualified
            ? qualified
                .Where(static c => c is not null)
                .Select(FormatClassCode)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];

        var description = item.Level > 0 ? $"{baseName} +{item.Level}" : baseName;

        return new ActivityItemSnapshot
        {
            Serial = item.Serial ?? Guid.Empty,
            Group = def?.Group ?? 0,
            Number = def?.Number ?? 0,
            Level = item.Level,
            Quantity = Math.Max(1, (int)Math.Ceiling(item.Durability)),
            Durability = (float)item.Durability,
            Sockets = sockets.Length > 0 || item.SocketCount == 0 ? sockets : new byte[item.SocketCount],
            HasSkill = item.HasSkill,
            HasLuck = hasLuck,
            OptionLevel = optionLevel,
            NameEn = nameEn,
            NameVi = nameVi,
            ExcellentOptions = excellentOptions,
            AncientSetName = ancientSetName,
            HarmonyOption = harmonyOption,
            HasGuardianOption = hasGuardianOption,
            SocketOptions = socketOptions,
            ClassCodes = classCodes,
            SortedOptions = options,
            Description = description,
            IsExcellent = isExcellent,
            IsAncient = isAncient,
        };
    }

    /// <summary>Normalizes a snapshot list: sorts options on each item and caps the total count at <see cref="MaxPerSnapshot"/> (64).</summary>
    /// <param name="snapshots">The raw snapshots.</param>
    /// <returns>The normalized, capped snapshot array.</returns>
    public static IReadOnlyList<ActivityItemSnapshot> Cap(IReadOnlyList<ActivityItemSnapshot>? snapshots)
    {
        if (snapshots is null || snapshots.Count == 0)
        {
            return [];
        }

        var count = Math.Min(snapshots.Count, MaxPerSnapshot);
        var result = new ActivityItemSnapshot[count];
        for (var i = 0; i < count; i++)
        {
            var snap = snapshots[i];
            var sorted = snap.SortedOptions is { Count: > 1 } opts
                ? opts.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase).ToArray()
                : snap.SortedOptions ?? [];
            result[i] = ReferenceEquals(sorted, snap.SortedOptions) ? snap : snap with { SortedOptions = sorted };
        }

        return result;
    }

    private static string ResolveLocalizedLevelName(ItemDefinition? def, byte level, CultureInfo culture, bool fallbackToNeutral)
    {
        if (def is null)
        {
            return string.Empty;
        }

        var raw = def.Name.GetTranslation(culture, fallbackToNeutral);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var parts = raw.Split(';');
        return level < parts.Length ? parts[level] : raw;
    }

    private static string FormatOption(ItemOptionLink link)
    {
        return link.ItemOption?.OptionType?.Name.ValueInNeutralLanguage is { Length: > 0 } typeName
            ? $"{typeName}:{link.Level}"
            : $"Option:{link.Level}";
    }

    private static string FormatClassCode(CharacterClass characterClass)
    {
        var name = characterClass.Name.ValueInNeutralLanguage;
        if (string.IsNullOrWhiteSpace(name))
        {
            return characterClass.Number.ToString(CultureInfo.InvariantCulture);
        }

        return name.Trim().ToLowerInvariant() switch
        {
            "dark wizard" or "soul master" or "grand master" => "DW",
            "dark knight" or "blade knight" or "blade master" => "DK",
            "fairy elf" or "muse elf" or "high elf" => "FE",
            "magic gladiator" or "duel master" => "MG",
            "dark lord" or "lord emperor" => "DL",
            "summoner" or "bloody summoner" or "dimension master" => "SU",
            "rage fighter" or "fist master" => "RF",
            _ => name.Trim(),
        };
    }
}
