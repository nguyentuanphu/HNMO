// <copyright file="PartyColorHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

/// <summary>Deterministic FNV-1a party badge color helper (§1.2).</summary>
public static class PartyColorHelper
{
    private static readonly string[] Colors =
    [
        "#2563eb",
        "#059669",
        "#d97706",
        "#dc2626",
        "#7c3aed",
        "#0891b2",
        "#db2777",
        "#4f46e5",
    ];

    /// <summary>Computes a deterministic hex color for <paramref name="partyKey"/>.</summary>
    /// <param name="partyKey">The party identifier or leader name.</param>
    /// <returns>A hex color string.</returns>
    public static string GetColor(string? partyKey)
    {
        if (string.IsNullOrWhiteSpace(partyKey))
        {
            return Colors[0];
        }

        uint hash = 2166136261u;
        foreach (var ch in partyKey)
        {
            hash ^= ch;
            hash *= 16777619u;
        }

        return Colors[hash % (uint)Colors.Length];
    }
}
