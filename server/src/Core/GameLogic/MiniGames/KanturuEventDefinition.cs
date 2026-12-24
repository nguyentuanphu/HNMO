// <copyright file="KanturuEventDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>How the Kanturu event runs. Without a name there is no message.</summary>
public class KanturuEventDefinition
{
    /// <summary>The usual number of the Nightmare.</summary>
    internal const short NightmareNumber = 361;

    /// <summary>Gets or sets the wave at the beginning, if there is one.</summary>
    public byte? IntroSpawnWaveNumber { get; set; }

    /// <summary>Gets or sets the name of the message at the beginning.</summary>
    public string IntroMessageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the state at the beginning.</summary>
    public KanturuState IntroState { get; set; } = KanturuState.MayaBattle;

    /// <summary>Gets or sets the detail of the state at the beginning.</summary>
    public byte IntroDetailState { get; set; } = 2;

    /// <summary>Gets or sets the time until the first phase.</summary>
    public TimeSpan IntroDuration { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets or sets the time between two attacks of Maya on the whole map; 0 for none.</summary>
    public TimeSpan MayaAttackInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Gets or sets the phases in their order.</summary>
    public IList<KanturuPhaseDefinition> Phases { get; set; } = [];

    /// <summary>Gets or sets the time after which the item which the map needs wears down again.</summary>
    public TimeSpan RequiredItemDurabilityLossInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets how much it wears down.</summary>
    public double RequiredItemDurabilityLoss { get; set; } = 1;

    /// <summary>Gets or sets the name of the message for whom has lost this item.</summary>
    public string RequiredItemDestroyedMessageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the message before the barrier opens.</summary>
    public string BarrierOpeningMessageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the time between the victory and the opening of the tower.</summary>
    public TimeSpan VictoryCinematicDuration { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets or sets the places which are closed until the victory.</summary>
    public IList<KanturuTerrainArea> BarrierAreas { get; set; } = [];

    /// <summary>Gets or sets how long the tower is open, if the settings of the start don't say it.</summary>
    public TimeSpan TowerOfRefinementDuration { get; set; } = TimeSpan.FromHours(23);

    /// <summary>Gets or sets how long before the end the players are warned.</summary>
    public TimeSpan TowerClosingWarningOffset { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets the name of the message when the tower opens.</summary>
    public string TowerConqueredMessageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the message before the tower closes.</summary>
    public string TowerClosingWarningMessageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the message when the tower closes.</summary>
    public string TowerClosedMessageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the message after the victory.</summary>
    public string VictoryMessageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the message after a defeat.</summary>
    public string DefeatMessageKey { get; set; } = string.Empty;

    /// <summary>Makes the usual event.</summary>
    /// <returns>The settings. The monsters only have a number.</returns>
    public static KanturuEventDefinition CreateDefault() => new()
    {
        IntroSpawnWaveNumber = 0,
        IntroMessageKey = nameof(PlayerMessage.KanturuMayaRises),
        RequiredItemDestroyedMessageKey = nameof(PlayerMessage.KanturuRequiredItemDestroyed),
        BarrierOpeningMessageKey = nameof(PlayerMessage.KanturuBarrierOpening),
        TowerConqueredMessageKey = nameof(PlayerMessage.KanturuTowerConquered),
        TowerClosingWarningMessageKey = nameof(PlayerMessage.KanturuTowerClosingWarning),
        TowerClosedMessageKey = nameof(PlayerMessage.KanturuTowerClosed),
        VictoryMessageKey = nameof(PlayerMessage.KanturuVictory),
        DefeatMessageKey = nameof(PlayerMessage.KanturuDefeat),
        BarrierAreas = [new() { StartX = 73, StartY = 144, EndX = 90, EndY = 195 }],
        Phases =
        [
            Wave("Left hand, monsters", KanturuWaveGroup.MayaLeftHand, 15, 1, 3, 40, [354, 360], nameof(PlayerMessage.KanturuPhase1Start)),
            Wave("Left hand", KanturuWaveGroup.MayaLeftHand, null, 2, 4, 1, [362], nameof(PlayerMessage.KanturuMayaLeftHandAppeared), nameof(PlayerMessage.KanturuPhase1Cleared), 120),
            Wave("Right hand, monsters", KanturuWaveGroup.MayaRightHand, 15, 3, 8, 40, [354, 360], nameof(PlayerMessage.KanturuPhase2Start)),
            Wave("Right hand", KanturuWaveGroup.MayaRightHand, null, 4, 9, 1, [363], nameof(PlayerMessage.KanturuMayaRightHandAppeared), nameof(PlayerMessage.KanturuPhase2Cleared), 120),
            Wave("Both hands, monsters", KanturuWaveGroup.MayaBothHands, 20, 5, 13, 20, [360, 359], nameof(PlayerMessage.KanturuPhase3Start)),
            Wave("Both hands", KanturuWaveGroup.MayaBothHands, null, 6, 14, 2, [362, 363], nameof(PlayerMessage.KanturuBothMayaHandsAppeared), nameof(PlayerMessage.KanturuMayaHandsFallen), 10),
            new()
            {
                Name = "Way to the Nightmare", Kind = KanturuPhaseKind.Transition, State = KanturuState.MayaBattle, DetailState = 16, Transition = new() { EntryPointX = 79, EntryPointY = 98 },
            },
            new()
            {
                Name = "Guardians of the Nightmare", State = KanturuState.NightmareBattle, DetailState = 1, TimeLimit = TimeSpan.FromMinutes(20), TimeLimitGroup = KanturuWaveGroup.Nightmare,
                SpawnWaveNumber = 7, KillTarget = 45, CountedMonsters = Monsters(357, 360, 358), Duration = TimeSpan.FromSeconds(3), StartMessageKey = nameof(PlayerMessage.KanturuNightmareGuardiansAppeared),
            },
            new()
            {
                Name = "Nightmare", Kind = KanturuPhaseKind.Nightmare, State = KanturuState.NightmareBattle, DetailState = 2, TimeLimitGroup = KanturuWaveGroup.Nightmare, StartDelay = TimeSpan.FromSeconds(3),
                SpawnWaveNumber = 8, KillTarget = 1, CountedMonsters = Monsters(NightmareNumber), StartMessageKey = nameof(PlayerMessage.KanturuNightmareAppeared),
                Nightmare = new()
                {
                    Monster = new() { Number = NightmareNumber },
                    HpPhases =
                    [
                        new() { HealthPercentage = 75, TeleportTargetX = 79, TeleportTargetY = 100, SummonWaveNumber = 9, MessageKey = nameof(PlayerMessage.KanturuNightmareTeleport2) },
                        new() { HealthPercentage = 50, TeleportTargetX = 78, TeleportTargetY = 124, SummonWaveNumber = 10, MessageKey = nameof(PlayerMessage.KanturuNightmareTeleport3) },
                        new() { HealthPercentage = 25, TeleportTargetX = 78, TeleportTargetY = 141, SummonWaveNumber = 11, MessageKey = nameof(PlayerMessage.KanturuNightmareTeleport4) },
                    ],
                },
            },
        ],
    };

    private static KanturuPhaseDefinition Wave(string name, KanturuWaveGroup group, int? minutes, byte wave, byte detail, int kills, short[] monsters, string start, string? end = null, int standbySeconds = 0) => new()
    {
        Name = name,
        State = KanturuState.MayaBattle,
        DetailState = detail,
        TimeLimit = minutes is { } value ? TimeSpan.FromMinutes(value) : null,
        TimeLimitGroup = group,
        SpawnWaveNumber = wave,
        KillTarget = kills,
        CountedMonsters = Monsters(monsters),
        StartMessageKey = start,
        CompletedMessageKey = end,
        StandbyDuration = TimeSpan.FromSeconds(standbySeconds),
    };

    private static IList<MonsterDefinition> Monsters(params short[] numbers) => [.. numbers.Select(x => new MonsterDefinition { Number = x })];
}
