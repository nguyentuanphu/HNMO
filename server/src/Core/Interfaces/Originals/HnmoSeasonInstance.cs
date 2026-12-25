// <copyright file="HnmoSeasonInstance.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The realm of this process. Stands in for the HNMO original until it moves here.</summary>
public static class HnmoSeasonInstance
{
    /// <summary>The environment variable with the realm.</summary>
    public const string EnvironmentVariable = "HNMO_SEASON";

    private const string Primary = "s6";

    private static readonly string[] SecondaryRealms = ["s9", "arena", "classic"];

    /// <summary>Gets the realm of this process.</summary>
    public static string Current { get; } = Normalize(Environment.GetEnvironmentVariable(EnvironmentVariable));

    /// <summary>Brings the name of a realm into its usual form.</summary>
    /// <param name="season">The name. Without one it's the first realm.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentException">There is no such realm.</exception>
    public static string Normalize(string? season) => season?.Trim().ToLowerInvariant() switch
    {
        null or "" or Primary => Primary,
        { } other when SecondaryRealms.Contains(other) => other,
        _ => throw new ArgumentException($"There is no realm {season}.", nameof(season)),
    };

    /// <summary>Determines whether the realm has the database which all realms share.</summary>
    /// <param name="season">The realm.</param>
    /// <returns><c>true</c>, if it has.</returns>
    public static bool IsPrimary(string? season) => Normalize(season) == Primary;

    /// <summary>Gets the distance of the ports of a realm to the ones of the first realm.</summary>
    /// <param name="season">The realm.</param>
    /// <returns>The distance.</returns>
    public static int PortOffsetFor(string? season) => 100 * AdminPortOffsetFor(season);

    /// <summary>Gets the distance of the port of the admin panel to the one of the first realm.</summary>
    /// <param name="season">The realm.</param>
    /// <returns>The distance.</returns>
    public static int AdminPortOffsetFor(string? season) => Array.IndexOf(SecondaryRealms, Normalize(season)) + 1;

    /// <summary>Gets the name of the database of a realm.</summary>
    /// <param name="season">The realm.</param>
    /// <param name="primaryDatabase">The database of the first realm.</param>
    /// <returns>The name.</returns>
    public static string DatabaseNameFor(string? season, string primaryDatabase = "hnmo")
        => IsPrimary(season) || primaryDatabase.EndsWith("_" + Normalize(season), StringComparison.Ordinal) ? primaryDatabase : $"{primaryDatabase}_{Normalize(season)}";

    /// <summary>Gets the name of the database which all realms share.</summary>
    /// <param name="database">The database of a realm.</param>
    /// <returns>The name.</returns>
    public static string SharedDatabaseName(string database)
        => SecondaryRealms.FirstOrDefault(x => database.EndsWith("_" + x, StringComparison.Ordinal)) is { } realm ? database[..^(realm.Length + 1)] : database;
}
