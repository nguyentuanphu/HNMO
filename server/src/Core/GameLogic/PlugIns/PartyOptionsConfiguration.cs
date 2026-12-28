// <copyright file="PartyOptionsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="PartyOptionsPlugIn"/>.</summary>
public class PartyOptionsConfiguration
{
    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets a value indicating whether joining a party by password is allowed.</summary>
    public bool AllowPasswordJoin { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether spot-party advertising is allowed.</summary>
    public bool AllowAutoSpotParty { get; set; } = true;

    /// <summary>Gets or sets the maximum party password length.</summary>
    public int MaxPasswordLength { get; set; } = 16;

    /// <summary>Gets or sets the configured hunting spot labels.</summary>
    public IList<string> HuntingSpots { get; set; } =
    [
        "Lorencia",
        "Devias",
        "LostTower 7",
        "Atlans 3",
        "Tarkan 2",
        "Icarus",
        "Kanturu 3",
    ];
}
