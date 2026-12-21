// <copyright file="SpecVectorsData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Pathfinding.Tests;

/// <summary>
/// Inline fixture copy of all 40 active spec v1.1 pathfinding vectors (PreCalculation excluded per Q3).
/// </summary>
internal static class SpecVectorsData
{
    public static readonly VectorCase[] All =
    [
        new("straight-cardinal-east-scoped", 16, 16, 1, [], (2, 5), (7, 5), true, true, false, null, null, null, null, true, [(3, 5, 2, 5), (4, 5, 3, 5), (5, 4, 4, 5), (6, 5, 5, 4), (7, 5, 6, 5)], 54),
        new("straight-cardinal-west-scoped", 16, 16, 1, [], (7, 5), (2, 5), true, true, false, null, null, null, null, true, [(6, 4, 7, 5), (5, 5, 6, 4), (4, 5, 5, 5), (3, 4, 4, 5), (2, 5, 3, 4)], 55),
        new("straight-4dir-east-full", 16, 16, 1, [], (2, 2), (5, 2), false, false, false, null, null, null, null, true, [(3, 2, 2, 2), (4, 2, 3, 2), (5, 2, 4, 2)], 14),
        new("diagonal-open-8dir-scoped", 16, 16, 1, [], (2, 2), (7, 7), true, true, false, null, null, null, null, true, [(3, 3, 2, 2), (4, 4, 3, 3), (5, 5, 4, 4), (6, 6, 5, 5), (7, 7, 6, 6)], 45),
        new("diagonal-4dir-staircase-full", 16, 16, 1, [], (2, 2), (4, 4), false, false, false, null, null, null, null, true, [(3, 2, 2, 2), (3, 3, 3, 2), (3, 4, 3, 3), (4, 4, 3, 4)], 25),
        new("weighted-cost-detour", 8, 8, 1, [(3, 1, 10), (3, 2, 10), (3, 3, 10), (3, 4, 10)], (2, 2), (4, 2), false, true, false, null, null, null, null, true, [(2, 1, 2, 2), (3, 0, 2, 1), (4, 1, 3, 0), (4, 2, 4, 1)], 23),
        new("start-equals-end-walkable", 16, 16, 1, [], (5, 5), (5, 5), true, true, false, null, null, null, null, true, [], 0),
        new("start-equals-end-blocked", 8, 8, 1, [(2, 2, 0)], (2, 2), (2, 2), true, true, false, null, null, null, null, true, [], 0),
        new("start-equals-end-safezone-excluded", 8, 8, 1, [(2, 2, 129)], (2, 2), (2, 2), true, true, false, null, null, null, null, true, [], 0),
        new("corner-cutting-8dir-allowed", 6, 6, 1, [(3, 2, 0), (2, 3, 0)], (2, 2), (3, 3), false, true, false, null, null, null, null, true, [(3, 3, 2, 2)], 4),
        new("corner-cutting-4dir-goes-around", 6, 6, 1, [(3, 2, 0), (2, 3, 0)], (2, 2), (3, 3), false, false, false, null, null, null, null, true, [(1, 2, 2, 2), (1, 3, 1, 2), (1, 4, 1, 3), (2, 4, 1, 4), (3, 4, 2, 4), (3, 3, 3, 4)], 30),
        new("corner-squeeze-isolated-8dir", 5, 5, 0, [(1, 1, 1), (2, 2, 1)], (1, 1), (2, 2), false, true, false, null, null, null, null, true, [(2, 2, 1, 1)], 1),
        new("corner-squeeze-isolated-4dir-unreachable", 5, 5, 0, [(1, 1, 1), (2, 2, 1)], (1, 1), (2, 2), false, false, false, null, null, null, null, false, null, 1),
        new("l-shape-obstacle-8dir", 8, 8, 1, [(4, 1, 0), (4, 2, 0), (4, 3, 0), (4, 4, 0), (3, 4, 0), (2, 4, 0)], (2, 2), (5, 3), true, true, false, null, null, null, null, true, [(3, 1, 2, 2), (4, 0, 3, 1), (5, 1, 4, 0), (5, 2, 5, 1), (5, 3, 5, 2)], 40),
        new("l-shape-obstacle-4dir", 8, 8, 1, [(4, 1, 0), (4, 2, 0), (4, 3, 0), (4, 4, 0), (3, 4, 0), (2, 4, 0)], (2, 2), (5, 3), false, false, false, null, null, null, null, true, [(2, 1, 2, 2), (3, 1, 2, 1), (3, 0, 3, 1), (4, 0, 3, 0), (5, 0, 4, 0), (5, 1, 5, 0), (5, 2, 5, 1), (5, 3, 5, 2)], 41),
        new("unreachable-walled-target", 8, 8, 1, [(5, 3, 0), (5, 4, 0), (5, 5, 0), (6, 3, 0), (6, 5, 0), (7, 3, 0), (7, 4, 0), (7, 5, 0)], (1, 1), (6, 4), false, true, false, null, null, null, null, false, null, 55),
        new("blocked-target-tile", 8, 8, 1, [(5, 2, 0)], (2, 2), (5, 2), true, true, false, null, null, null, null, false, null, 63),
        new("blocked-start-exits-to-walkable", 8, 8, 1, [(2, 2, 0)], (2, 2), (4, 2), true, true, false, null, null, null, null, true, [(3, 2, 2, 2), (4, 2, 3, 2)], 22),
        new("safezone-band-included", 8, 8, 1, [(4, 0, 129), (4, 1, 129), (4, 2, 129), (4, 3, 129), (4, 4, 129), (4, 5, 129), (4, 6, 129), (4, 7, 129)], (2, 3), (6, 3), true, true, true, null, null, null, null, true, [(3, 4, 2, 3), (4, 5, 3, 4), (5, 4, 4, 5), (6, 3, 5, 4)], 50),
        new("safezone-band-excluded", 8, 8, 1, [(4, 0, 129), (4, 1, 129), (4, 2, 129), (4, 3, 129), (4, 4, 129), (4, 5, 129), (4, 6, 129), (4, 7, 129)], (2, 3), (6, 3), true, true, false, null, null, null, null, false, null, 32),
        new("safezone-plus-zero-cost-still-blocked", 5, 5, 128, [(1, 1, 1), (3, 1, 1)], (1, 1), (3, 1), false, true, true, null, null, null, null, false, null, 1),
        new("scoped-diff-15-accepted", 256, 256, 1, [], (100, 100), (115, 100), true, true, false, null, null, null, null, true, [(101, 101, 100, 100), (102, 102, 101, 101), (103, 103, 102, 102), (104, 104, 103, 103), (105, 103, 104, 104), (106, 103, 105, 103), (107, 102, 106, 103), (108, 101, 107, 102), (109, 102, 108, 101), (110, 102, 109, 102), (111, 101, 110, 102), (112, 100, 111, 101), (113, 99, 112, 100), (114, 99, 113, 99), (115, 100, 114, 99)], 248),
        new("scoped-diff-16-x-rejected", 256, 256, 1, [], (100, 100), (116, 100), true, true, false, null, null, null, null, false, null, 0),
        new("scoped-diff-16-y-rejected", 256, 256, 1, [], (100, 100), (100, 116), true, true, false, null, null, null, null, false, null, 0),
        new("scoped-8x8-segment-clip-fails", 24, 24, 1, [(11, 7, 0), (11, 8, 0), (11, 9, 0), (11, 10, 0), (11, 11, 0), (11, 12, 0), (11, 13, 0), (11, 14, 0)], (10, 10), (12, 10), true, true, false, null, null, null, null, false, null, 24),
        new("scoped-8x8-segment-clip-full-succeeds", 24, 24, 1, [(11, 7, 0), (11, 8, 0), (11, 9, 0), (11, 10, 0), (11, 11, 0), (11, 12, 0), (11, 13, 0), (11, 14, 0)], (10, 10), (12, 10), false, true, false, null, null, null, null, true, [(10, 9, 10, 10), (9, 8, 10, 9), (10, 7, 9, 8), (11, 6, 10, 7), (12, 7, 11, 6), (12, 8, 12, 7), (13, 9, 12, 8), (12, 10, 13, 9)], 163),
        new("edge-255-no-byte-wrap", 256, 256, 1, [], (254, 254), (255, 255), true, true, false, null, null, null, null, true, [(255, 255, 254, 254)], 7),
        new("edge-255-to-0-no-wrap-full", 256, 256, 0, [(255, 10, 1), (0, 10, 1)], (255, 10), (0, 10), false, true, false, null, null, null, null, false, null, 1),
        new("small-grid-start-outside-in-scoped", 6, 6, 1, [], (6, 6), (5, 5), true, true, false, null, null, null, null, true, [(5, 5, 6, 6)], 1),
        new("search-limit-0-distance-1-succeeds", 10, 3, 0, [(0, 1, 1), (1, 1, 1), (2, 1, 1), (3, 1, 1), (4, 1, 1), (5, 1, 1), (6, 1, 1), (7, 1, 1), (8, 1, 1), (9, 1, 1)], (0, 1), (1, 1), false, false, false, 0, null, null, null, true, [(1, 1, 0, 1)], 1),
        new("search-limit-0-distance-2-fails", 10, 3, 0, [(0, 1, 1), (1, 1, 1), (2, 1, 1), (3, 1, 1), (4, 1, 1), (5, 1, 1), (6, 1, 1), (7, 1, 1), (8, 1, 1), (9, 1, 1)], (0, 1), (2, 1), false, false, false, 0, null, null, null, false, null, 1),
        new("search-limit-3-distance-4-succeeds", 10, 3, 0, [(0, 1, 1), (1, 1, 1), (2, 1, 1), (3, 1, 1), (4, 1, 1), (5, 1, 1), (6, 1, 1), (7, 1, 1), (8, 1, 1), (9, 1, 1)], (0, 1), (4, 1), false, false, false, 3, null, null, null, true, [(1, 1, 0, 1), (2, 1, 1, 1), (3, 1, 2, 1), (4, 1, 3, 1)], 4),
        new("search-limit-3-distance-5-fails", 10, 3, 0, [(0, 1, 1), (1, 1, 1), (2, 1, 1), (3, 1, 1), (4, 1, 1), (5, 1, 1), (6, 1, 1), (7, 1, 1), (8, 1, 1), (9, 1, 1)], (0, 1), (5, 1), false, false, false, 3, null, null, null, false, null, 4),
        new("search-limit-negative-start-equals-end", 10, 3, 0, [(0, 1, 1), (1, 1, 1), (2, 1, 1), (3, 1, 1), (4, 1, 1), (5, 1, 1), (6, 1, 1), (7, 1, 1), (8, 1, 1), (9, 1, 1)], (0, 1), (0, 1), false, false, false, -1, null, null, null, true, [], 0),
        new("max-distance-precheck-reject", 20, 20, 1, [], (10, 10), (14, 10), false, true, false, null, null, null, 3, false, null, 0),
        new("max-distance-detour-reject", 16, 16, 1, [(11, 7, 0), (11, 8, 0), (11, 9, 0), (11, 10, 0), (11, 11, 0), (11, 12, 0)], (10, 10), (12, 10), false, true, false, null, null, null, 4, false, null, 4),
        new("heuristic-none-est-2", 12, 12, 1, [(5, 2, 0), (5, 3, 0), (5, 4, 0), (5, 5, 0)], (2, 3), (8, 3), false, true, false, null, "none", 2, null, true, [(3, 3, 2, 3), (4, 2, 3, 3), (5, 1, 4, 2), (6, 2, 5, 1), (7, 3, 6, 2), (8, 3, 7, 3)], 84),
        new("heuristic-manhattan-est-12", 12, 12, 1, [(5, 2, 0), (5, 3, 0), (5, 4, 0), (5, 5, 0)], (2, 3), (8, 3), false, true, false, null, "manhattan", 12, null, true, [(3, 3, 2, 3), (4, 2, 3, 3), (5, 1, 4, 2), (6, 2, 5, 1), (7, 3, 6, 2), (8, 3, 7, 3)], 8),
        new("heuristic-euclidean-est-2", 12, 12, 1, [(5, 2, 0), (5, 3, 0), (5, 4, 0), (5, 5, 0)], (2, 3), (8, 3), false, true, false, null, "euclidean", 2, null, true, [(3, 3, 2, 3), (4, 2, 3, 3), (5, 1, 4, 2), (6, 2, 5, 1), (7, 2, 6, 2), (8, 3, 7, 2)], 8),
        new("heuristic-chebyshev-est-2", 12, 12, 1, [(5, 2, 0), (5, 3, 0), (5, 4, 0), (5, 5, 0)], (2, 3), (8, 3), false, true, false, null, "chebyshev", 2, null, true, [(3, 3, 2, 3), (4, 2, 3, 3), (5, 1, 4, 2), (6, 1, 5, 1), (7, 2, 6, 1), (8, 3, 7, 2)], 7),
    ];

    internal sealed record VectorCase(
        string Id,
        int Width,
        int Height,
        byte DefaultValue,
        (byte X, byte Y, byte Value)[] Overrides,
        (byte X, byte Y) Start,
        (byte X, byte Y) End,
        bool Scoped,
        bool AllowDiagonals,
        bool IncludeSafezone,
        int? SearchLimit,
        string? HeuristicName,
        int? HeuristicEstimate,
        int? MaxDistance,
        bool ExpectedFound,
        (byte X, byte Y, byte PrevX, byte PrevY)[]? ExpectedPath,
        int? ExpectedClosedCount)
    {
        public override string ToString() => this.Id;
    }
}
