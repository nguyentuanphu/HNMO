// <copyright file="DataInitialization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Version097d;

using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.MiniGames.Doppelganger;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.Raklion;
using HNMO.Network.PlugIns;
using HNMO.Persistence.Initialization.PlugIns.CharacterCreated;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix.TestAccounts;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Data initialization plug-in for Classic Version 0.97d (<see cref="GameVersion.Version097d"/>).
/// </summary>
[Guid("7D97D04C-6B4C-429E-9120-7A4F2B8C097D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DataInitialization097d_Name), Description = nameof(PlugInResources.DataInitialization097d_Description), ResourceType = typeof(PlugInResources))]
public class DataInitialization : DataInitializationBase
{
    private static readonly IReadOnlySet<Type> DisabledByDefaultClassicPlugIns = new HashSet<Type>
    {
        typeof(CashShopFeaturePlugIn),
        typeof(CastleSiegePlugIn),
        typeof(CrywolfPlugIn),
        typeof(DoppelgangerFeaturePlugIn),
        typeof(ImperialGuardianFeaturePlugIn),
        typeof(KanturuStartPlugIn),
        typeof(RaklionPlugIn),
        typeof(GensFeaturePlugIn),
        typeof(GensBattleZonePlugIn),
        typeof(GensMembershipPlugIn),
        typeof(GensRankingPlugIn),
        typeof(GensRelationshipRulesPlugIn),
        typeof(MountChainPlugIn),
        typeof(SeasonNineSystemsPlugIn),
        typeof(SeasonNineEventsPlugIn),
        typeof(ArenaPlugIn),
        typeof(CombiningLeftoversPlugIn),
        typeof(SeasonPlanPlugIn),
        typeof(OfflineLevelingChatCommandPlugIn),
        typeof(UltimateAutoPlayPlugIn),
        typeof(AddManaRaysForMagicGladiator),
        typeof(AddCrescentMoonSlashForDarkKnight),
        typeof(AddStarfallForFairyElf),
        typeof(AddSpiralSlashForMagicGladiator),
        typeof(LearnSkillsByLevelPlugIn),
    };

    private static readonly IReadOnlySet<NpcWindow> NonClassicNpcWindows = new HashSet<NpcWindow>
    {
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
    };

    /// <summary>
    /// Initializes a new instance of the <see cref="DataInitialization"/> class.
    /// </summary>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public DataInitialization(IPersistenceContextProvider persistenceContextProvider, ILoggerFactory loggerFactory)
        : base(persistenceContextProvider, loggerFactory)
    {
    }

    /// <summary>Gets the identifier by which Classic 0.97d initialization is selected.</summary>
    public static string Id => "0.97d";

    /// <summary>
    /// Gets the golden monsters whose version isn't known, but which appear in the golden invasion of Classic (owner, 2026-12-25):
    /// Golden Goblin, Golden Lizard King, Golden Vepar, Golden Tantallos and Golden Wheel.
    /// </summary>
    internal static IReadOnlySet<short> GoldenMonsters { get; } = new HashSet<short> { 78, 80, 81, 82, 83 };

    /// <inheritdoc />
    public override string Key => Id;

    /// <inheritdoc />
    public override string Caption => "0.97d - Classic";

    /// <inheritdoc />
    protected override IInitializer GameConfigurationInitializer => new GameConfigurationInitializer(this.Context, this.GameConfiguration);

    /// <inheritdoc />
    protected override IGameMapsInitializer GameMapsInitializer => new VersionSeasonSix.GameMapsInitializer(this.Context, this.GameConfiguration);

    /// <inheritdoc />
    protected override IInitializer? TestAccountsInitializer => new ClassicTestAccountsInitialization(this.Context, this.GameConfiguration);

    /// <inheritdoc />
    protected override void CreateGameClientDefinition()
    {
        var classicClient = this.Context.CreateNew<GameClientDefinition>();
        classicClient.SetGuid(97);
        classicClient.Season = 0;
        classicClient.Episode = 97;
        classicClient.Language = ClientLanguage.English;
        classicClient.Version = [0x30, 0x39, 0x37, 0x30, 0x34];
        classicClient.Serial = Encoding.ASCII.GetBytes("4zYGWgYggf9ZENHc");
        classicClient.Description = "Version 0.97d Client";

        var openSourceClient = this.Context.CreateNew<GameClientDefinition>();
        openSourceClient.SetGuid(0x204D);
        openSourceClient.Season = 106;
        openSourceClient.Episode = 3;
        openSourceClient.Language = ClientLanguage.English;
        openSourceClient.Version = [0x32, 0x30, 0x34, 0x30, 0x34];
        openSourceClient.Serial = "k1Pk2jcET48mxL3b"u8.ToArray();
        openSourceClient.Description = "HNMO (Classic 0.97d)";
    }

    /// <inheritdoc />
    protected override void PostInitializeGameConfiguration()
    {
        RestrictToVersion097d(this.GameConfiguration);
        Updates.HolidayBoxContentsSeeder.RestrictClassic(this.Context, this.GameConfiguration);
    }

    /// <inheritdoc />
    protected override void ConfigurePlugIn(Type plugInType, PlugInConfiguration plugInConfiguration, ReferenceHandler referenceHandler)
    {
        if (DisabledByDefaultClassicPlugIns.Contains(plugInType))
        {
            plugInConfiguration.IsActive = false;
        }

        if (plugInType == typeof(MuHelperFeaturePlugIn))
        {
            plugInConfiguration.SetConfiguration(
                new MuHelperConfiguration
                {
                    Enabled = false,
                    MaxLevel = ClassicRules.MaximumLevel,
                },
                referenceHandler);
        }
        else if (plugInType == typeof(UltimateAutoPlayPlugIn))
        {
            plugInConfiguration.SetConfiguration(
                new UltimateAutoPlayConfiguration
                {
                    Enabled = false,
                },
                referenceHandler);
        }
        else if (plugInType == typeof(MissionsPlugIn))
        {
            plugInConfiguration.SetConfiguration(
                new MissionsConfiguration
                {
                    Missions = MissionsConfiguration.CreateDefaultMissions(isClassic: true),
                },
                null);
        }
    }

    private static void RestrictToVersion097d(GameConfiguration configuration)
    {
        configuration.MaximumLevel = ClassicRules.MaximumLevel;
        configuration.MaximumMasterLevel = ClassicRules.MaximumMasterLevel;
        configuration.MasterExperienceRate = 0;

        foreach (var map in configuration.Maps)
        {
            map.IsActive = ClassicRules.AllowedMaps.Contains((map.Number, map.Discriminator));
        }

        foreach (var warp in configuration.WarpList.Where(w => w.Gate?.Map?.IsActive != true).ToList())
        {
            configuration.WarpList.Remove(warp);
        }

        foreach (var characterClass in configuration.CharacterClasses)
        {
            characterClass.IsActive = ClassicRules.AllowedCharacterClassNumbers.Contains(characterClass.Number);
        }

        foreach (var miniGame in configuration.MiniGameDefinitions)
        {
            miniGame.IsActive = miniGame.Type switch
            {
                MiniGameType.BloodCastle => miniGame.GameLevel is >= 1 and <= ClassicRules.HighestBloodCastle,
                MiniGameType.DevilSquare => miniGame.GameLevel is >= 1 and <= ClassicRules.HighestDevilSquare,
                _ => false,
            };

            if ((miniGame.Type == MiniGameType.BloodCastle && miniGame.GameLevel == 6)
                || (miniGame.Type == MiniGameType.DevilSquare && miniGame.GameLevel == 4))
            {
                miniGame.MaximumCharacterLevel = ClassicRules.MaximumLevel;
                miniGame.MaximumSpecialCharacterLevel = ClassicRules.MaximumLevel;
            }
        }

        foreach (var monster in configuration.Monsters)
        {
            if ((monster.IntroducedIn == GameVersion.Unknown && !GoldenMonsters.Contains(monster.Number))
                || monster.IntroducedIn > GameVersion.Version097d
                || NonClassicNpcWindows.Contains(monster.NpcWindow))
            {
                monster.IsActive = false;
            }
        }

        TrialQuestsUpdatePlugIn097d.CloseTrialQuests(configuration);
        ClassicEventData.ReplaceDevilSquareMonsters(configuration);

        foreach (var item in configuration.Items)
        {
            if (item.IntroducedIn == GameVersion.Unknown || item.IntroducedIn > GameVersion.Version097d)
            {
                item.IsActive = false;
            }
        }

        // Classic maintains its own 0.97d-only Cash Shop catalog, disabled and off sale by default.
        if (configuration.CashShopConfiguration is { } cashShop)
        {
            var unsupportedPackages = cashShop.Packages
                .Where(pkg => pkg.Products.Count == 0 || pkg.Products.Any(p => p.ItemDefinition is not { IsActive: true }))
                .ToList();
            foreach (var package in unsupportedPackages)
            {
                cashShop.Packages.Remove(package);
            }

            foreach (var package in cashShop.Packages)
            {
                package.IsForSale = false;
            }
        }
    }
}
