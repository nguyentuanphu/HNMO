// <copyright file="StartupOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Globalization;

/// <summary>What the host wants from this start, from the arguments and the environment.</summary>
/// <param name="args">The arguments, as <see cref="StartupDevPreset.NormalizeArgs"/> returned them.</param>
/// <param name="getVariable">Gets a variable of the environment.</param>
public sealed class StartupOptions(IReadOnlyList<string> args, Func<string, string?> getVariable)
{
    private const string VersionPrefix = "-version:";

    /// <summary>Gets a value indicating whether everything is only kept in memory.</summary>
    public bool IsDemo { get; } = Has(args, "-demo");

    /// <summary>Gets a value indicating whether the database is made anew. All its data is lost then.</summary>
    public bool Reinitialize { get; } = Has(args, "-reinit");

    /// <summary>Gets a value indicating whether the game servers and the chat server start with the program.</summary>
    public bool AutoStart { get; } = Has(args, "-autostart") || Has(args, "-demo");

    /// <summary>Gets the version of the first data; <c>null</c> for the one of the realm.</summary>
    public string? DataVersion { get; } = args.FirstOrDefault(x => x.StartsWith(VersionPrefix, StringComparison.OrdinalIgnoreCase))?[VersionPrefix.Length..].Trim() is { Length: > 0 } version ? version : null;

    /// <summary>Gets the distance which the host adds to the ports of new data in memory. A real database ignores it.</summary>
    /// <remarks>Whoever needs it has to look at <see cref="IsDemo"/>, too. So a wrong value is found in each case.</remarks>
    /// <exception cref="StartupCancelledException">It isn't a whole number.</exception>
    public int PortOffset => getVariable("HNMO_PORT_OFFSET")?.Trim() switch
    {
        null or "" => 0,
        { } text when int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var offset) => offset,
        var text => throw new StartupCancelledException($"HNMO_PORT_OFFSET must be a whole number, but it's \"{text}\"."),
    };

    /// <summary>Gets a value indicating whether there should be accounts for tests. In memory, there are always some; a database gets them only with its first data.</summary>
    public bool CreateTestAccounts => this.IsDemo || getVariable("HNMO_TEST_ACCOUNTS") == "1";

    /// <summary>Gets a value indicating whether there should be two more accounts, for tests of guilds and friends. Only in memory.</summary>
    public bool CreateSocialTestAccounts => this.IsDemo && getVariable("HNMO_SOCIAL_TEST_ACCOUNTS") == "1";

    private static bool Has(IEnumerable<string> args, string name) => args.Contains(name, StringComparer.OrdinalIgnoreCase);
}
