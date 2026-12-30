// <copyright file="SeasonRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>Central registry of <see cref="SeasonCapabilities"/> descriptors keyed by <see cref="RealmKind"/> and string aliases.</summary>
public static class SeasonRegistry
{
    private static readonly HashSet<NpcWindow> NonClassicWindowsSet =
    [
        NpcWindow.ElphisRefinery,
        NpcWindow.PetTrainer,
        NpcWindow.RefineStoneMaking,
        NpcWindow.RemoveJohOption,
        NpcWindow.IllusionTemple,
        NpcWindow.ChaosCardCombination,
        NpcWindow.CherryBlossomBranchesAssembly,
        NpcWindow.CombineLuckyItem,
        NpcWindow.CastleSeniorNPC,
        NpcWindow.CastleSiegeGateNpc,
        NpcWindow.CastleSiegeLeverNpc,
        NpcWindow.CastleSiegeGuardsman,
        NpcWindow.DelgadoLuckyCoinRegistration,
        NpcWindow.DoorkeeperTitusDuelWatch,
        NpcWindow.LugardDoppelgangerEntry,
        NpcWindow.JerintGaionEvententry,
        NpcWindow.JuliaWarpMarketServer,
        NpcWindow.SeedMaster,
        NpcWindow.SeedResearcher,
        NpcWindow.Lahap,
    ];

    private static readonly Dictionary<string, RealmKind> KeyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["s63"] = RealmKind.SeasonSix,
        ["s6"] = RealmKind.SeasonSix,
        ["s6.3"] = RealmKind.SeasonSix,
        ["season6"] = RealmKind.SeasonSix,
        ["seasonsix"] = RealmKind.SeasonSix,
        ["season-six"] = RealmKind.SeasonSix,
        ["s9"] = RealmKind.SeasonNine,
        ["season9"] = RealmKind.SeasonNine,
        ["seasonnine"] = RealmKind.SeasonNine,
        ["season-nine"] = RealmKind.SeasonNine,
        ["arena"] = RealmKind.Arena,
        ["classic"] = RealmKind.Classic,
        ["0.97d"] = RealmKind.Classic,
        ["097d"] = RealmKind.Classic,
    };

    private static readonly ConcurrentDictionary<RealmKind, SeasonCapabilities> Registry = CreateDefaultRegistry();

    /// <summary>Gets the set of NPC windows excluded from Classic 0.97d realms.</summary>
    public static IReadOnlySet<NpcWindow> NonClassicWindows => NonClassicWindowsSet;

    /// <summary>Gets all registered season capability descriptors.</summary>
    public static IReadOnlyCollection<SeasonCapabilities> All => [.. Registry.Values.OrderBy(x => x.RealmKind)];

    /// <summary>Gets the <see cref="SeasonCapabilities"/> descriptor for <paramref name="realm"/>.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <returns>The registered descriptor.</returns>
    public static SeasonCapabilities Get(RealmKind realm)
        => Registry.TryGetValue(realm, out var capabilities)
            ? capabilities
            : throw new ArgumentOutOfRangeException(nameof(realm), realm, "No season capabilities registered for this realm.");

    /// <summary>Maps <paramref name="realm"/> to the canonical <see cref="HNMO.Interfaces.HnmoSeasonInstance"/> key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    /// <param name="realm">The realm kind.</param>
    /// <returns>The normalized season key accepted by <see cref="HNMO.Interfaces.HnmoSeasonInstance.Normalize"/>.</returns>
    public static string ToFeatureSeasonKey(RealmKind realm) => realm switch
    {
        RealmKind.SeasonSix => "s6",
        RealmKind.SeasonNine => "s9",
        RealmKind.Arena => "arena",
        RealmKind.Classic => "classic",
        _ => "s6",
    };

    /// <summary>Tries to resolve a season descriptor by canonical key or known alias (case-insensitive).</summary>
    /// <param name="key">The season key or alias.</param>
    /// <param name="capabilities">The resolved descriptor, if found.</param>
    /// <returns><c>true</c> if resolved; otherwise <c>false</c>.</returns>
    public static bool TryGet(string? key, out SeasonCapabilities? capabilities)
    {
        capabilities = null;
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmed = key.Trim();
        if (KeyAliases.TryGetValue(trimmed, out var aliasKind) && Registry.TryGetValue(aliasKind, out var aliasCaps))
        {
            capabilities = aliasCaps;
            return true;
        }

        foreach (var entry in Registry.Values)
        {
            if (string.Equals(entry.Key, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                capabilities = entry;
                return true;
            }
        }

        return false;
    }

    /// <summary>Registers or replaces a <see cref="SeasonCapabilities"/> descriptor.</summary>
    /// <param name="capabilities">The descriptor to register.</param>
    /// <returns>The previously registered descriptor for the same <see cref="RealmKind"/>, if any.</returns>
    public static SeasonCapabilities? Register(SeasonCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        var hadPrevious = Registry.TryGetValue(capabilities.RealmKind, out var previous);
        Registry[capabilities.RealmKind] = capabilities;
        return hadPrevious ? previous : null;
    }

    /// <summary>Restores the four built-in season capability descriptors.</summary>
    public static void ResetDefaults()
    {
        Registry.Clear();
        foreach (var (realm, descriptor) in CreateDefaultDescriptors())
        {
            Registry[realm] = descriptor;
        }
    }

    private static bool AllowAllClasses(CharacterClass characterClass) => true;

    private static bool AllowAllMaps(GameMapDefinition map) => true;

    private static bool AllowAllCrafting(ItemCrafting crafting) => true;

    private static bool AllowAllWindows(NpcWindow window) => true;

    private static bool AllowAllMiniGames(MiniGameDefinition definition) => true;

    private static bool RejectPentagramItems(int itemGroup, int itemNumber) => false;

    private static bool IsSeasonNinePentagramItem(int itemGroup, int itemNumber)
        => itemGroup == 12 && itemNumber is >= 200 and <= 214;

    private static bool IsClassicClassAllowed(CharacterClass characterClass)
        => characterClass.Number is 0 or 2 or 4 or 6 or 8 or 10 or 12;

    private static bool IsClassicMapAllowed(GameMapDefinition map)
        => map.Number == 9 ? map.Discriminator is >= 1 and <= 4 : map.Number is >= 0 and <= 16;

    private static bool IsClassicCraftingAllowed(ItemCrafting crafting)
        => crafting.Number is (>= 1 and <= 8) or 11;

    private static bool IsClassicWindowAllowed(NpcWindow window)
        => !NonClassicWindowsSet.Contains(window);

    private static bool IsClassicMiniGameAllowed(MiniGameDefinition definition)
        => definition is { Type: MiniGameType.BloodCastle, GameLevel: >= 1 and <= 6 }
            or { Type: MiniGameType.DevilSquare, GameLevel: >= 1 and <= 4 };

    private static ConcurrentDictionary<RealmKind, SeasonCapabilities> CreateDefaultRegistry()
        => new(CreateDefaultDescriptors());

    private static KeyValuePair<RealmKind, SeasonCapabilities>[] CreateDefaultDescriptors() =>
    [
        new(RealmKind.SeasonSix, new SeasonCapabilities
        {
            RealmKind = RealmKind.SeasonSix,
            Key = "s63",
            DisplayName = "Season 6.3",
            MaximumNormalLevel = 400,
            DefaultMasterLevelCap = 200,
            MinimumMonsterLevelForMasterExperience = 95,
            SupportsMasterSkills = true,
            SupportsMuun = false,
            SupportsPentagram = false,
            SupportsHarmony = true,
            SupportsSocketItems = true,
            SupportsLevel380 = true,
            SupportsAncient = true,
            SupportsGens = true,
            SupportsCashShop = true,
            SupportsCastleSiege = true,
            SupportsEndgameSystems = true,
            IsArena = false,
            IsClassic = false,
            IsClassAllowed = AllowAllClasses,
            IsMapAllowed = AllowAllMaps,
            IsCraftingAllowed = AllowAllCrafting,
            IsWindowAllowed = AllowAllWindows,
            IsMiniGameAllowed = AllowAllMiniGames,
            AcceptsPentagramItem = RejectPentagramItems,
        }),
        new(RealmKind.SeasonNine, new SeasonCapabilities
        {
            RealmKind = RealmKind.SeasonNine,
            Key = "s9",
            DisplayName = "Season 9",
            MaximumNormalLevel = 400,
            DefaultMasterLevelCap = 200,
            MinimumMonsterLevelForMasterExperience = 95,
            SupportsMasterSkills = true,
            SupportsMuun = true,
            SupportsPentagram = true,
            SupportsHarmony = true,
            SupportsSocketItems = true,
            SupportsLevel380 = true,
            SupportsAncient = true,
            SupportsGens = true,
            SupportsCashShop = true,
            SupportsCastleSiege = true,
            SupportsEndgameSystems = true,
            IsArena = false,
            IsClassic = false,
            IsClassAllowed = AllowAllClasses,
            IsMapAllowed = AllowAllMaps,
            IsCraftingAllowed = AllowAllCrafting,
            IsWindowAllowed = AllowAllWindows,
            IsMiniGameAllowed = AllowAllMiniGames,
            AcceptsPentagramItem = IsSeasonNinePentagramItem,
        }),
        new(RealmKind.Arena, new SeasonCapabilities
        {
            RealmKind = RealmKind.Arena,
            Key = "arena",
            DisplayName = "Arena",
            MaximumNormalLevel = 400,
            DefaultMasterLevelCap = 200,
            MinimumMonsterLevelForMasterExperience = 95,
            SupportsMasterSkills = true,
            SupportsMuun = false,
            SupportsPentagram = false,
            SupportsHarmony = true,
            SupportsSocketItems = true,
            SupportsLevel380 = true,
            SupportsAncient = true,
            SupportsGens = true,
            SupportsCashShop = false,
            SupportsCastleSiege = false,
            SupportsEndgameSystems = false,
            IsArena = true,
            IsClassic = false,
            IsClassAllowed = AllowAllClasses,
            IsMapAllowed = AllowAllMaps,
            IsCraftingAllowed = AllowAllCrafting,
            IsWindowAllowed = AllowAllWindows,
            IsMiniGameAllowed = AllowAllMiniGames,
            AcceptsPentagramItem = RejectPentagramItems,
        }),
        new(RealmKind.Classic, new SeasonCapabilities
        {
            RealmKind = RealmKind.Classic,
            Key = "classic",
            DisplayName = "Classic 0.97d",
            MaximumNormalLevel = 350,
            DefaultMasterLevelCap = 0,
            MinimumMonsterLevelForMasterExperience = 255,
            SupportsMasterSkills = false,
            SupportsMuun = false,
            SupportsPentagram = false,
            SupportsHarmony = false,
            SupportsSocketItems = false,
            SupportsLevel380 = false,
            SupportsAncient = false,
            SupportsGens = false,
            SupportsCashShop = true,
            SupportsCastleSiege = false,
            SupportsEndgameSystems = false,
            IsArena = false,
            IsClassic = true,
            IsClassAllowed = IsClassicClassAllowed,
            IsMapAllowed = IsClassicMapAllowed,
            IsCraftingAllowed = IsClassicCraftingAllowed,
            IsWindowAllowed = IsClassicWindowAllowed,
            IsMiniGameAllowed = IsClassicMiniGameAllowed,
            AcceptsPentagramItem = RejectPentagramItems,
        }),
    ];
}
