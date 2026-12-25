// <copyright file="StartupDevPreset.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>The usual arguments for a developer. Stands in for the HNMO original until it moves here.</summary>
public static class StartupDevPreset
{
    private const string Flag = "-devfast";
    private const string AutoStart = "-autostart";
    private const string ResolverPrefix = "-resolveIP:";

    /// <summary>Adds the arguments for a developer, if they are wanted, and removes the flag for them.</summary>
    /// <param name="args">The arguments of the program.</param>
    /// <param name="getVariable">Gets a variable of the environment.</param>
    /// <returns>The arguments with which the program goes on.</returns>
    public static string[] NormalizeArgs(IReadOnlyCollection<string> args, Func<string, string?> getVariable)
    {
        List<string> result = [.. args.Where(x => !Is(x, Flag))];
        if (result.Count == args.Count && !Is(getVariable("ASPNETCORE_ENVIRONMENT"), "Development") && getVariable("HNMO_DEV_FAST")?.Trim().ToLowerInvariant() is not ("1" or "true" or "yes"))
        {
            return [.. result];
        }

        if (!result.Exists(x => Is(x, AutoStart) || Is(x, "-noautostart")))
        {
            result.Add(AutoStart);
        }

        if (!result.Exists(x => x.StartsWith(ResolverPrefix, StringComparison.OrdinalIgnoreCase)) && string.IsNullOrWhiteSpace(getVariable("RESOLVE_IP")))
        {
            result.Add(ResolverPrefix + "loopback");
        }

        return [.. result];
    }

    private static bool Is(string? value, string name) => string.Equals(value, name, StringComparison.OrdinalIgnoreCase);
}
