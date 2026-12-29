// <copyright file="SeasonCapabilities.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>Immutable descriptor defining the level caps, feature flags, and rule predicates for a realm season.</summary>
public sealed record SeasonCapabilities
{
    /// <summary>Gets the realm identifier.</summary>
    public required RealmKind RealmKind { get; init; }

    /// <summary>Gets the canonical short key for this season (for example <c>"s63"</c>, <c>"s9"</c>, <c>"arena"</c>, <c>"classic"</c>).</summary>
    public required string Key { get; init; }

    /// <summary>Gets the display name for this season.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Gets the maximum normal character level.</summary>
    public required int MaximumNormalLevel { get; init; }

    /// <summary>Gets the default maximum master level cap.</summary>
    public required int DefaultMasterLevelCap { get; init; }

    /// <summary>Gets the minimum monster level granting master experience.</summary>
    public required int MinimumMonsterLevelForMasterExperience { get; init; }

    /// <summary>Gets a value indicating whether master skills and master leveling are supported.</summary>
    public required bool SupportsMasterSkills { get; init; }

    /// <summary>Gets a value indicating whether Muun companions are supported.</summary>
    public required bool SupportsMuun { get; init; }

    /// <summary>Gets a value indicating whether Pentagram and Errtel systems are supported.</summary>
    public required bool SupportsPentagram { get; init; }

    /// <summary>Gets a value indicating whether Jewel of Harmony options are supported.</summary>
    public required bool SupportsHarmony { get; init; }

    /// <summary>Gets a value indicating whether socket items are supported.</summary>
    public required bool SupportsSocketItems { get; init; }

    /// <summary>Gets a value indicating whether level 380 Guardian options are supported.</summary>
    public required bool SupportsLevel380 { get; init; }

    /// <summary>Gets a value indicating whether ancient item sets are supported.</summary>
    public required bool SupportsAncient { get; init; }

    /// <summary>Gets a value indicating whether the Gens faction system is supported.</summary>
    public required bool SupportsGens { get; init; }

    /// <summary>Gets a value indicating whether the Cash Shop is supported.</summary>
    public required bool SupportsCashShop { get; init; }

    /// <summary>Gets a value indicating whether Castle Siege is supported.</summary>
    public required bool SupportsCastleSiege { get; init; }

    /// <summary>Gets a value indicating whether endgame systems are supported.</summary>
    public required bool SupportsEndgameSystems { get; init; }

    /// <summary>Gets a value indicating whether this realm uses Arena tournament rules.</summary>
    public bool IsArena { get; init; }

    /// <summary>Gets a value indicating whether this realm uses Classic 0.97d rules.</summary>
    public bool IsClassic { get; init; }

    /// <summary>Gets the predicate determining whether a character class is permitted in this season.</summary>
    public required Func<CharacterClass, bool> IsClassAllowed { get; init; }

    /// <summary>Gets the predicate determining whether a map definition is permitted in this season.</summary>
    public required Func<GameMapDefinition, bool> IsMapAllowed { get; init; }

    /// <summary>Gets the predicate determining whether a crafting recipe is permitted in this season.</summary>
    public required Func<ItemCrafting, bool> IsCraftingAllowed { get; init; }

    /// <summary>Gets the predicate determining whether an NPC window is permitted in this season.</summary>
    public required Func<NpcWindow, bool> IsWindowAllowed { get; init; }

    /// <summary>Gets the predicate determining whether a mini-game definition is permitted in this season.</summary>
    public required Func<MiniGameDefinition, bool> IsMiniGameAllowed { get; init; }

    /// <summary>Gets the predicate determining whether an item group/number can be worn in the Pentagram slot.</summary>
    public required Func<int, int, bool> AcceptsPentagramItem { get; init; }
}
