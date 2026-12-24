// <copyright file="KanturuPhaseDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>A part of the Kanturu event.</summary>
public class KanturuPhaseDefinition
{
    /// <summary>Gets or sets the name, which only the log shows.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets what happens.</summary>
    public KanturuPhaseKind Kind { get; set; }

    /// <summary>Gets or sets the state which the players see.</summary>
    public KanturuState State { get; set; }

    /// <summary>Gets or sets the detail of the state.</summary>
    public byte DetailState { get; set; }

    /// <summary>Gets or sets the time limit, if one begins here.</summary>
    public TimeSpan? TimeLimit { get; set; }

    /// <summary>Gets or sets the phases with which it shares the time limit.</summary>
    public KanturuWaveGroup? TimeLimitGroup { get; set; }

    /// <summary>Gets or sets the wave of monsters, if one comes.</summary>
    public byte? SpawnWaveNumber { get; set; }

    /// <summary>Gets or sets the time until the monsters come.</summary>
    public TimeSpan StartDelay { get; set; }

    /// <summary>Gets or sets the number of necessary kills.</summary>
    public int KillTarget { get; set; }

    /// <summary>Gets or sets the monsters which count.</summary>
    public IList<MonsterDefinition> CountedMonsters { get; set; } = [];

    /// <summary>Gets or sets how long it lasts, if no kills are necessary.</summary>
    public TimeSpan? Duration { get; set; }

    /// <summary>Gets or sets the name of the message at the beginning, if there is one.</summary>
    public string? StartMessageKey { get; set; }

    /// <summary>Gets or sets the name of the message at the end, if there is one.</summary>
    public string? CompletedMessageKey { get; set; }

    /// <summary>Gets or sets the pause afterwards, in which others can enter.</summary>
    public TimeSpan StandbyDuration { get; set; }

    /// <summary>Gets or sets the settings of a transition.</summary>
    public KanturuTransitionDefinition? Transition { get; set; }

    /// <summary>Gets or sets the settings of the Nightmare.</summary>
    public KanturuNightmareDefinition? Nightmare { get; set; }
}
