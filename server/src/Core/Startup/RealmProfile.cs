// <copyright file="RealmProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization;

/// <summary>What belongs to a realm on this host: its database, its ports, its log and its first data.</summary>
/// <param name="season">The name of the realm. Without one, it's the first realm.</param>
/// <exception cref="ArgumentException">There is no such realm.</exception>
public sealed class RealmProfile(string? season)
{
    private const string FirstLogPath = "logs/log.txt";

    /// <summary>Gets the name of the realm.</summary>
    public string Season { get; } = HnmoSeasonInstance.Normalize(season);

    /// <summary>Gets a value indicating whether it's another realm than the first one.</summary>
    public bool IsSecondary => !HnmoSeasonInstance.IsPrimary(this.Season);

    /// <summary>Gets the name of the database.</summary>
    public string DatabaseName => HnmoSeasonInstance.DatabaseNameFor(this.Season);

    /// <summary>Gets the distance of the ports to the ones of the first realm.</summary>
    public int PortOffset => HnmoSeasonInstance.PortOffsetFor(this.Season);

    /// <summary>Gets the distance of the port of the admin panel to the one of the first realm.</summary>
    public int AdminPortOffset => HnmoSeasonInstance.AdminPortOffsetFor(this.Season);

    /// <summary>Gets the version of the first data, if the host doesn't choose another one.</summary>
    public string DefaultDataVersion => this.Kind == RealmKind.Classic ? ClassicDataInitialization.Id : SeasonSixDataInitialization.Id;

    /// <summary>Gets the rules of the realm.</summary>
    public RealmKind Kind => this.Season switch
    {
        "s9" => RealmKind.SeasonNine,
        "arena" => RealmKind.Arena,
        "classic" => RealmKind.Classic,
        _ => RealmKind.SeasonSix,
    };

    /// <summary>Gets the path of a log. Each realm runs in its own process, and two of them can't write into the same file.</summary>
    /// <param name="path">The path in the settings.</param>
    /// <returns>The path for this realm. Only the usual path changes.</returns>
    public string GetLogPath(string path = FirstLogPath)
        => this.IsSecondary && path.Replace('\\', '/').EndsWith(FirstLogPath, StringComparison.OrdinalIgnoreCase)
            ? $"{path[..^".txt".Length]}-{this.Season}.txt"
            : path;
}
