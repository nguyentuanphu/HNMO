// <copyright file="ActivityItemSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Globalization;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Compact serializable snapshot of an item before or after an activity event.</summary>
public sealed record ActivityItemSnapshot
{
    /// <summary>Maximum number of item snapshots kept per side (before or after) on a single event.</summary>
    public const int MaxPerSnapshot = 64;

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
        var baseName = def is null
            ? string.Empty
            : (culture is not null ? def.Name.GetTranslation(culture) : null) ?? def.Name.ValueInNeutralLanguage;
        var options = item.ItemOptions
            .Select(o => o.ItemOption?.OptionType?.Name.ValueInNeutralLanguage is { Length: > 0 } typeName
                ? $"{typeName}:{o.Level}"
                : $"Option:{o.Level}")
            .OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var sockets = item.SocketCount > 0
            ? item.ItemOptions
                .Where(o => o.ItemOption?.OptionType == ItemOptionTypes.SocketOption)
                .OrderBy(o => o.Index)
                .Select(o => (byte)Math.Clamp(o.Level, 0, byte.MaxValue))
                .ToArray()
            : [];
        var isExcellent = item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent);
        var isAncient = item.ItemSetGroups.Count > 0
            || item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.AncientOption);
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
}
