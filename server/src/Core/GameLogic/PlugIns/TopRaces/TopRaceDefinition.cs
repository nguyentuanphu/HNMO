// <copyright file="TopRaceDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopRaces;

/// <summary>Definition of a single competitive race.</summary>
public sealed class TopRaceDefinition
{
    /// <summary>Gets or sets the unique race ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this race is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the English title.</summary>
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese title.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the tracked metric.</summary>
    public TopRaceKind Kind { get; set; }

    /// <summary>Gets or sets the race period.</summary>
    public TopRacePeriod Period { get; set; } = TopRacePeriod.Weekly;

    /// <summary>Gets or sets the class grouping scope.</summary>
    public TopRaceScope Scope { get; set; } = TopRaceScope.AllClasses;

    /// <summary>Gets or sets the base class index (0..6) when <see cref="Scope"/> is <see cref="TopRaceScope.OneClass"/>.</summary>
    public int TargetClass { get; set; }

    /// <summary>Gets or sets the event filter for <see cref="TopRaceKind.EventWins"/>.</summary>
    public TopRaceEvent EventFilter { get; set; } = TopRaceEvent.Any;

    /// <summary>Gets or sets custom start (<c>yyyy-MM-dd HH:mm</c> in <see cref="TopRacesConfiguration.TimeZone"/>).</summary>
    public string Start { get; set; } = string.Empty;

    /// <summary>Gets or sets custom end (<c>yyyy-MM-dd HH:mm</c> in <see cref="TopRacesConfiguration.TimeZone"/>).</summary>
    public string End { get; set; } = string.Empty;

    /// <summary>Gets or sets the minimum score required to win a prize.</summary>
    public long Minimum { get; set; } = 1;

    /// <summary>Gets or sets the rank prize tiers.</summary>
    public List<TopRacePrize> Prizes { get; set; } = [];
}
