// <copyright file="SeasonNineEventsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.SeasonNine.Events;

/// <summary>Configuration for <see cref="SeasonNineEventsPlugIn"/>.</summary>
public sealed class SeasonNineEventsConfiguration
{
    /// <summary>Gets or sets a value indicating whether Season 9 events are enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether events are restricted to Season 9 realms.</summary>
    public bool SeasonNineOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Acheron Guardian is enabled.</summary>
    public bool AcheronGuardianEnabled { get; set; } = true;

    /// <summary>Gets or sets the Acheron Guardian map number.</summary>
    public short AcheronMapNumber { get; set; } = 91;

    /// <summary>Gets or sets a value indicating whether Arca Battle is enabled.</summary>
    public bool ArcaBattleEnabled { get; set; } = true;

    /// <summary>Gets or sets the Arca Battle minimum guild participants.</summary>
    public int ArcaBattleMinParticipants { get; set; } = 2;

    /// <summary>Gets or sets a value indicating whether Chaos Castle Survival is enabled.</summary>
    public bool ChaosCastleSurvivalEnabled { get; set; } = true;

    /// <summary>Gets or sets the Chaos Castle Survival minimum participants.</summary>
    public int ChaosCastleSurvivalMinParticipants { get; set; } = 2;

    /// <summary>Gets or sets a value indicating whether Tormented Square is enabled.</summary>
    public bool TormentedSquareEnabled { get; set; } = true;

    /// <summary>Gets or sets the Tormented Square minimum participants.</summary>
    public int TormentedSquareMinParticipants { get; set; } = 2;

    /// <summary>Gets or sets the registration window in minutes.</summary>
    public int RegistrationMinutes { get; set; } = 5;

    /// <summary>Gets or sets the default event duration in minutes.</summary>
    public int EventDurationMinutes { get; set; } = 20;

    /// <summary>Gets or sets the maximum participants per event.</summary>
    public int MaxParticipants { get; set; } = 100;

    /// <summary>Gets or sets the Battle Trophy item group for Arca Battle exchange.</summary>
    public byte BattleTrophyGroup { get; set; } = 14;

    /// <summary>Gets or sets the Battle Trophy item number for Arca Battle exchange.</summary>
    public short BattleTrophyNumber { get; set; } = 216;

    /// <summary>Gets or sets the Battle Trophies required per exchange.</summary>
    public int BattleTrophiesRequired { get; set; } = 10;
}
