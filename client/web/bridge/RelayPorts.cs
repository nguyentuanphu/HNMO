using HNMO.Interfaces;

/// <summary>
/// Ports the game relay (/relay) never connects to (audit 2.8): HNMO's own services that aren't game servers. The
/// relay frames game packets only, but a visitor shouldn't reach the database or the admin panels through it.
/// </summary>
internal static class RelayPorts
{
    /// <summary>PostgreSQL's default port, refused even when HNMO's database runs on another one.</summary>
    public const int PostgresDefaultPort = 5432;

    private static readonly int[] AdminPortOffsets =
        HnmoSeasonInstance.AllSeasons.Select(season => season.AdminPortOffset)
            .Append(HnmoSeasonInstance.SplitSeasonSixAdminPortOffset)
            .Distinct()
            .ToArray();

    /// <summary>Returns the admin panel ports for every realm in <see cref="HnmoSeasonInstance.AllSeasons"/>, and Season 6.3's own port next to a Shared Host.</summary>
    /// <param name="adminPort">The base (Season 6.3) admin panel port.</param>
    /// <returns>The refused admin panel ports across all realms.</returns>
    public static IReadOnlyList<int> AdminPortsFor(int adminPort) =>
        AdminPortOffsets.Select(offset => adminPort + offset).ToArray();

    /// <summary>Whether the relay refuses a port.</summary>
    /// <param name="port">The requested port.</param>
    /// <param name="databasePort">HNMO's database port.</param>
    /// <param name="adminPort">Season 6.3's admin panel port (every realm's admin panel port from <see cref="HnmoSeasonInstance.AllSeasons"/> is refused).</param>
    /// <param name="webPort">This web server's port.</param>
    /// <returns><c>true</c> if the port is refused.</returns>
    /// <remarks>RelayRouting checks the requested port and again the port it really dials (after the bridge offset).</remarks>
    public static bool IsRefused(int port, int databasePort, int adminPort, int webPort) =>
        port == PostgresDefaultPort
        || port == databasePort
        || port == webPort
        || AdminPortOffsets.Any(offset => port == adminPort + offset);
}
