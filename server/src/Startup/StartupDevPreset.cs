// <copyright file="StartupDevPreset.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Developer fast-startup preset opted in explicitly via <c>-devfast</c> or <c>HNMO_DEV_FAST=1</c>.
/// Leaves production and default startup behavior completely untouched when unset.
/// </summary>
internal static class StartupDevPreset
{
    /// <summary>
    /// CLI switch that enables the developer fast-startup preset.
    /// </summary>
    public const string Flag = "-devfast";

    /// <summary>
    /// Environment variable that enables the developer fast-startup preset when truthy.
    /// </summary>
    public const string EnvVar = "HNMO_DEV_FAST";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="args"/> or <see cref="EnvVar"/> explicitly enables the preset.
    /// </summary>
    /// <param name="args">Command-line arguments passed to the host.</param>
    /// <param name="getEnv">Optional environment lookup override for deterministic tests.</param>
    public static bool IsEnabled(string[] args, Func<string, string?>? getEnv = null)
    {
        if (args.Any(a => a.Equals(Flag, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var lookup = getEnv ?? Environment.GetEnvironmentVariable;
        var raw = lookup(EnvVar)?.Trim();
        return raw is "1"
            || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "on", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Normalizes startup arguments for fast local iteration when <see cref="IsEnabled"/> is <see langword="true"/>:
    /// defaults IP resolution to loopback (avoiding slow external IP probes) and enables autostart unless explicitly opted out.
    /// Returns <paramref name="args"/> unchanged when the preset is not active.
    /// </summary>
    /// <param name="args">Original command-line arguments.</param>
    /// <param name="getEnv">Optional environment lookup override for deterministic tests.</param>
    public static string[] NormalizeArgs(string[] args, Func<string, string?>? getEnv = null)
    {
        if (!IsEnabled(args, getEnv))
        {
            return args;
        }

        var lookup = getEnv ?? Environment.GetEnvironmentVariable;
        var normalized = new List<string>(args.Length + 2);
        normalized.AddRange(args);

        var hasResolveIpArg = args.Any(a => a.StartsWith("-resolveIP:", StringComparison.OrdinalIgnoreCase));
        var hasResolveIpEnv = !string.IsNullOrWhiteSpace(lookup("RESOLVE_IP"));
        if (!hasResolveIpArg && !hasResolveIpEnv)
        {
            normalized.Add("-resolveIP:loopback");
        }

        var hasAutoStart = args.Any(a => a.Equals("-autostart", StringComparison.OrdinalIgnoreCase));
        var hasNoAutoStart = args.Any(a => a.Equals("-noautostart", StringComparison.OrdinalIgnoreCase));
        if (!hasAutoStart && !hasNoAutoStart)
        {
            normalized.Add("-autostart");
        }

        return normalized.ToArray();
    }
}
