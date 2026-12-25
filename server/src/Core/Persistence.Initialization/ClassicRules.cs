// <copyright file="ClassicRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.DataModel.Configuration;

/// <summary>Takes out of the data of Season 6 what Classic 0.97d doesn't have. Most of it stays there, but isn't active.</summary>
public static class ClassicRules
{
    private static readonly HashSet<byte> Classes = [0, 2, 4, 6, 8, 10, 12];

    private static readonly HashSet<byte> ChaosMixes = [1, 2, 3, 4, 5, 6, 7, 8, 11];

    private static readonly HashSet<NpcWindow> OtherWindows =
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

    /// <summary>Determines whether Classic has a map.</summary>
    /// <param name="number">The number.</param>
    /// <param name="discriminator">Tells maps with the same number apart.</param>
    /// <returns><c>true</c>, if it has the map.</returns>
    public static bool HasMap(short number, int discriminator)
        => number == 9 ? discriminator is >= 1 and <= 4 : number is >= 0 and <= 16 && discriminator == 0;

    /// <summary>Determines whether Classic has a mini game.</summary>
    /// <param name="type">The kind of the game.</param>
    /// <param name="level">The level of the game.</param>
    /// <returns><c>true</c>, if it has the game.</returns>
    public static bool HasMiniGame(MiniGameType type, byte level) => type switch
    {
        MiniGameType.BloodCastle => level is >= 1 and <= 6,
        MiniGameType.DevilSquare => level is >= 1 and <= 4,
        _ => false,
    };

    /// <summary>Takes the mixes from the chaos goblin which Classic doesn't have.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <remarks>Unconfirmed: that every NPC with the chaos machine is meant.</remarks>
    public static void RestrictChaosMixes(GameConfiguration configuration)
    {
        foreach (var goblin in configuration.Monsters.Where(x => x.NpcWindow == NpcWindow.ChaosMachine))
        {
            foreach (var mix in goblin.ItemCraftings.Where(x => !ChaosMixes.Contains(x.Number)).ToList())
            {
                goblin.ItemCraftings.Remove(mix);
            }
        }
    }

    /// <summary>Switches off what Classic doesn't have.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <remarks>The packages of the shop come last, because they need to know which items are active.</remarks>
    public static void Restrict(GameConfiguration configuration)
    {
        foreach (var map in configuration.Maps.Where(x => !HasMap(x.Number, x.Discriminator)))
        {
            map.IsActive = false;
        }

        foreach (var warp in configuration.WarpList.Where(x => x.Gate?.Map is { IsActive: false }).ToList())
        {
            configuration.WarpList.Remove(warp);
        }

        foreach (var characterClass in configuration.CharacterClasses.Where(x => !Classes.Contains(x.Number)))
        {
            characterClass.IsActive = false;
        }

        foreach (var miniGame in configuration.MiniGameDefinitions.Where(x => !HasMiniGame(x.Type, x.GameLevel)))
        {
            miniGame.IsActive = false;
        }

        foreach (var monster in configuration.Monsters.Where(x => IsNewer(x.IntroducedIn) || OtherWindows.Contains(x.NpcWindow)))
        {
            monster.IsActive = false;
        }

        foreach (var item in configuration.Items.Where(x => IsNewer(x.IntroducedIn)))
        {
            item.IsActive = false;
        }

        RestrictCashShop(configuration.CashShopConfiguration);
    }

    private static bool IsNewer(GameVersion version) => version is GameVersion.Unknown or > GameVersion.Version097d;

    private static void RestrictCashShop(CashShopConfiguration? shop)
    {
        foreach (var package in shop?.Packages.ToList() ?? [])
        {
            if (package.Products.Count == 0 || package.Products.Any(x => x.ItemDefinition is { IsActive: false }))
            {
                shop!.Packages.Remove(package);
            }
            else
            {
                package.IsForSale = false;
            }
        }
    }
}
