// <copyright file="KanturuNightmareDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>How the Nightmare fights.</summary>
public class KanturuNightmareDefinition
{
    /// <summary>Gets or sets the Nightmare; without a value it is the usual one.</summary>
    public MonsterDefinition? Monster { get; set; }

    /// <summary>Gets or sets how long the game waits for it.</summary>
    public TimeSpan SpawnTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets the time after which its health is compared again.</summary>
    public TimeSpan HealthCheckInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets or sets the time before it flees.</summary>
    public TimeSpan TeleportDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets or sets the skill whose animation is shown as its special attack.</summary>
    public short SpecialAttackSkillNumber { get; set; } = 14;

    /// <summary>Gets or sets the time between two special attacks.</summary>
    public TimeSpan SpecialAttackInterval { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Gets or sets the detail of the state as soon as it is there.</summary>
    public byte BattleDetailState { get; set; } = 3;

    /// <summary>Gets or sets what it does when it loses health.</summary>
    public IList<KanturuNightmareHpPhase> HpPhases { get; set; } = [];
}
