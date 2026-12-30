// <copyright file="SeasonSlotAllocationPlanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Zero-collision port &amp; database slot for one season (<c>HVR-110-S2-PREP</c>).</summary>
public sealed record SeasonSlotAllocation(
    string SeasonKey,
    int SlotIndex,
    int PortOffset,
    int AdminPort,
    int ConnectServerPort,
    int GameServerStartPort,
    int GameServerEndPort,
    int ChatPort,
    string DatabaseName);

/// <summary>
/// Dynamic, non-breaking port-block and DB-name allocator for <c>N</c> seasons:
/// preserves exact <c>1.0.9</c> slots for <c>s6</c> (+0), <c>s9</c> (+100), <c>arena</c> (+200), <c>classic</c> (+300),
/// and allocates zero-collision slots (+400, +500, ...) for <c>s2</c> and additional realms.
/// </summary>
public static class SeasonSlotAllocationPlanner
{
    /// <summary>Default base AdminPanel port.</summary>
    public const int BaseAdminPort = 8095;

    /// <summary>Default base ConnectServer port.</summary>
    public const int BaseConnectServerPort = 44405;

    /// <summary>Default base GameServer start port.</summary>
    public const int BaseGameServerStartPort = 45901;

    /// <summary>Default GameServer ports per season.</summary>
    public const int GameServerPortsPerSeason = 80;

    /// <summary>Default base ChatServer port.</summary>
    public const int BaseChatPort = 55980;

    /// <summary>
    /// Allocates zero-collision <c>AdminPort</c>, <c>ConnectServerPort</c>, <c>GameServer</c> range, <c>ChatPort</c>,
    /// and <c>DatabaseName</c> for <paramref name="seasonKeys"/> without any hardcoded 4-season cap.
    /// </summary>
    public static IReadOnlyList<SeasonSlotAllocation> Allocate(
        IReadOnlyList<string> seasonKeys,
        string baseDatabaseName = "hnmo",
        int baseAdminPort = BaseAdminPort,
        int baseConnectServerPort = BaseConnectServerPort,
        int baseGameServerStartPort = BaseGameServerStartPort,
        int baseChatPort = BaseChatPort)
    {
        ArgumentNullException.ThrowIfNull(seasonKeys);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDatabaseName);

        var result = new List<SeasonSlotAllocation>(seasonKeys.Count);
        var usedSlots = new HashSet<int>();
        var nextDynamicSlot = HnmoSeasonInstance.AllSeasons.Count; // 4+

        foreach (var rawKey in seasonKeys)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rawKey);
            var key = rawKey.Trim().ToLowerInvariant();

            int slotIndex;
            string dbName;

            if (HnmoSeasonInstance.TryParse(key, out var canonical)
                && HnmoSeasonInstance.AllSeasons.FirstOrDefault(s => string.Equals(s.Key, canonical, StringComparison.OrdinalIgnoreCase)) is { } descriptor)
            {
                slotIndex = descriptor.PortOffset / 100;
                usedSlots.Add(slotIndex);
                dbName = canonical == HnmoSeasonInstance.SeasonSix
                    ? baseDatabaseName
                    : $"{baseDatabaseName}_{canonical}";
            }
            else
            {
                while (usedSlots.Contains(nextDynamicSlot))
                {
                    nextDynamicSlot++;
                }

                slotIndex = nextDynamicSlot++;
                usedSlots.Add(slotIndex);
                dbName = $"{baseDatabaseName}_{SanitizeKey(key)}";
            }

            var offset = slotIndex * 100;
            var gsStart = baseGameServerStartPort + offset;
            var gsEnd = gsStart + GameServerPortsPerSeason - 1;

            result.Add(new SeasonSlotAllocation(
                SeasonKey: key,
                SlotIndex: slotIndex,
                PortOffset: offset,
                AdminPort: baseAdminPort + slotIndex,
                ConnectServerPort: baseConnectServerPort + offset,
                GameServerStartPort: gsStart,
                GameServerEndPort: gsEnd,
                ChatPort: baseChatPort + slotIndex,
                DatabaseName: dbName));
        }

        return result;
    }

    private static string SanitizeKey(string key) =>
        string.Concat(Array.FindAll(key.ToCharArray(), c => char.IsLetterOrDigit(c) || c == '_'));
}
