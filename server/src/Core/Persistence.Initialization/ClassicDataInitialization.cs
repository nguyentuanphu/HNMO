// <copyright file="ClassicDataInitialization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MuHelper;
using Microsoft.Extensions.Logging;

/// <summary>Writes the first data of Classic 0.97d. It's the data of Season 6 without what came later.</summary>
/// <param name="contextProvider">The provider of the contexts.</param>
/// <param name="content">The content of the game.</param>
/// <param name="loggerFactory">The logger factory.</param>
[Guid("7D97D04C-6B4C-429E-9120-7A4F2B8C097D")]
[PlugIn]
public class ClassicDataInitialization(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory)
    : DataInitializationBase(contextProvider, content, loggerFactory)
{
    /// <summary>The key of the version.</summary>
    public const string Id = "0.97d";

    /// <summary>The plug-ins for things which came later. Some of them belong to HNMO and aren't in this project.</summary>
    private static readonly HashSet<Guid> LaterPlugIns =
    [
        new("8F5E4988-DB22-4313-BDBD-09A680AD92F8"), // CashShopFeaturePlugIn
        new("3E8B5C27-9D41-4A6F-B2C8-7F1D6E0A9B34"), // CrywolfPlugIn
        new("A4C7E2D9-3B5F-4E81-9C06-7D1F2B8E5A43"), // DoppelgangerFeaturePlugIn
        new("7E3B9C15-2D84-4F60-A1B7-5C9E0D6F2A38"), // ImperialGuardianFeaturePlugIn
        new("A8F3C2D1-9E74-4ECB-8963-08A3697278C4"), // KanturuStartPlugIn
        new("C5A1E7D3-8B24-4F69-9E0A-6D3B2F7C4E18"), // RaklionPlugIn
        new("3C2B9D57-6E1A-4F84-9B0D-7A5E2C8F1D46"), // GensFeaturePlugIn
        new("A7C2E915-3B48-4F6D-8E21-6D9B0F4C5A83"), // GensBattleZonePlugIn
        new("8F4E1A62-0B7C-4D39-A5E8-2C6D9B3F7E14"), // GensMembershipPlugIn
        new("D3F86B2A-9C17-4E05-A4B9-8E1C7D2F6053"), // GensRankingPlugIn
        new("F2A6C83D-1B79-4E54-9C0E-7D5B3A8F1E29"), // GensRelationshipRulesPlugIn
        new("B93F5E71-2C64-48D3-8E1A-4D7F6B209145"), // MountChainPlugIn
        new("7C2E9D14-5B08-4F61-8A32-1E9B4C7D8E05"), // SeasonNineSystemsPlugIn
        new("E4A92C61-8B3F-4D1A-A52C-9F04E7B62109"), // SeasonNineEventsPlugIn
        new("8E4C2A71-6B93-4D05-A1F8-3C7E9D2B5A64"), // ArenaPlugIn
        new("D62C91E4-4A18-4D72-8F1B-3C5E9A204711"), // CombiningLeftoversPlugIn
        new("F08D3B19-7C42-4850-A6B2-2E1C8D503792"), // SeasonPlanPlugIn
        new("A1C4E7F2-3B8D-4A09-8E5C-2D6F0B3A7E14"), // OfflineLevelingChatCommandPlugIn
        new("C4E7B1A2-8D3F-4E91-9A2B-7F5C1E3D8904"), // UltimateAutoPlayPlugIn
        new("D83347DB-4D33-47E9-B898-5EDB2777B8A1"), // AddManaRaysForMagicGladiator
    ];

    /// <inheritdoc />
    public override string Key => Id;

    /// <inheritdoc />
    public override string Caption => "0.97d - Classic";

    /// <inheritdoc />
    protected override IReadOnlyList<GameClientProfile> Clients => GameClientProfile.Classic;

    /// <inheritdoc />
    protected override bool UseClassicPvp => true;

    /// <inheritdoc />
    protected override void OnContentAdded(GameConfiguration configuration)
    {
        GlobalSettings.ApplyClassic(configuration);
        ClassicRules.RestrictChaosMixes(configuration);
    }

    /// <inheritdoc />
    protected override void OnVersionsSet(GameConfiguration configuration) => ClassicRules.Restrict(configuration);

    /// <inheritdoc />
    /// <remarks>Missing: the settings of the automatic play, which belong to HNMO. It's only switched off here.</remarks>
    protected override void ChangePlugIn(PlugInSettings.Entry settings)
    {
        if (LaterPlugIns.Contains(settings.Type.GUID))
        {
            settings.IsActive = false;
        }

        if (settings.CustomConfiguration is MuHelperConfiguration helper)
        {
            helper.Enabled = false;
            helper.MaxLevel = 350;
        }
    }
}
