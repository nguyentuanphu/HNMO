// <copyright file="HnmoHostMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;

/// <summary>
/// Selects which standalone host role a server process runs in.
/// </summary>
public enum HnmoHostMode
{
    /// <summary>
    /// Default mode running shared services and game realm components in a single process.
    /// </summary>
    AllInOne,

    /// <summary>
    /// Shared host mode serving cross-realm services such as ConnectServer and AdminPanel.
    /// </summary>
    Shared,

    /// <summary>
    /// Standalone realm mode serving a single season and registering with a shared host.
    /// </summary>
    Realm,
}

/// <summary>
/// Parses <see cref="HnmoHostMode"/> from command-line arguments and the <see cref="EnvironmentVariableName"/> environment variable.
/// </summary>
public static class HnmoHostModeParser
{
    /// <summary>
    /// The environment variable specifying the host mode (<c>allinone</c>, <c>shared</c>, or <c>realm</c>).
    /// </summary>
    public const string EnvironmentVariableName = "HNMO_HOST_MODE";

    private const string ModeArgPrefixColon = "--mode:";
    private const string ModeArgPrefixEquals = "--mode=";

    /// <summary>
    /// Attempts to parse a <see cref="EnvironmentVariableName"/> value without falling back on unknown inputs.
    /// </summary>
    /// <param name="value">The raw mode string.</param>
    /// <param name="mode">The parsed mode when valid; otherwise <see cref="HnmoHostMode.AllInOne"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> matched <c>allinone</c>, <c>shared</c>, or <c>realm</c>.</returns>
    public static bool TryParse(string? value, out HnmoHostMode mode)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            mode = HnmoHostMode.AllInOne;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "allinone":
                mode = HnmoHostMode.AllInOne;
                return true;
            case "shared":
                mode = HnmoHostMode.Shared;
                return true;
            case "realm":
                mode = HnmoHostMode.Realm;
                return true;
            default:
                mode = HnmoHostMode.AllInOne;
                return false;
        }
    }

    /// <summary>
    /// Parses a <see cref="EnvironmentVariableName"/> value. Null or blank resolves to <see cref="HnmoHostMode.AllInOne"/>;
    /// any unknown non-empty value throws <see cref="ArgumentException"/>.
    /// </summary>
    /// <param name="value">The raw environment variable value.</param>
    /// <returns>The parsed <see cref="HnmoHostMode"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is non-empty and not recognized.</exception>
    public static HnmoHostMode Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return HnmoHostMode.AllInOne;
        }

        return TryParse(value, out var mode)
            ? mode
            : throw new ArgumentException($"Unknown host mode '{value.Trim()}'. Supported values: 'allinone', 'shared', or 'realm'.", nameof(value));
    }

    /// <summary>
    /// Resolves the active <see cref="HnmoHostMode"/> from command-line arguments, falling back to
    /// <see cref="EnvironmentVariableName"/> when no <c>--mode</c> flag is provided.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>The resolved <see cref="HnmoHostMode"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when an invalid <c>--mode</c> argument or environment variable value is supplied.</exception>
    public static HnmoHostMode Resolve(IEnumerable<string>? args)
        => Resolve(args, Environment.GetEnvironmentVariable(EnvironmentVariableName));

    /// <summary>
    /// Resolves the active <see cref="HnmoHostMode"/> from command-line arguments, falling back to
    /// <paramref name="environmentValue"/> when no <c>--mode</c> flag is provided.
    /// </summary>
    /// <param name="args">Command-line arguments supporting <c>--mode:host</c>, <c>--mode=host</c>, <c>--mode:realm</c>, <c>--mode=realm</c>, <c>--mode:shared</c>, <c>--mode=shared</c>, <c>--mode:allinone</c>, and <c>--mode=allinone</c>.</param>
    /// <param name="environmentValue">The raw value of <see cref="EnvironmentVariableName"/>.</param>
    /// <returns>The resolved <see cref="HnmoHostMode"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when an invalid <c>--mode</c> argument or environment variable value is supplied.</exception>
    public static HnmoHostMode Resolve(IEnumerable<string>? args, string? environmentValue)
    {
        HnmoHostMode? fromArgs = null;
        if (args is not null)
        {
            foreach (var arg in args)
            {
                if (string.IsNullOrEmpty(arg))
                {
                    continue;
                }

                string? rawValue = null;
                if (arg.StartsWith(ModeArgPrefixColon, StringComparison.OrdinalIgnoreCase))
                {
                    rawValue = arg[ModeArgPrefixColon.Length..];
                }
                else if (arg.StartsWith(ModeArgPrefixEquals, StringComparison.OrdinalIgnoreCase))
                {
                    rawValue = arg[ModeArgPrefixEquals.Length..];
                }
                else if (string.Equals(arg, "--mode", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("Missing value for '--mode'. Supported values: 'host', 'realm', 'shared', or 'allinone'.", nameof(args));
                }

                if (rawValue is not null)
                {
                    fromArgs = ParseCliValue(rawValue, nameof(args));
                }
            }
        }

        return fromArgs ?? Parse(environmentValue);
    }

    private static HnmoHostMode ParseCliValue(string rawValue, string paramName)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            throw new ArgumentException("Empty value for '--mode'. Supported values: 'host', 'realm', 'shared', or 'allinone'.", paramName);
        }

        return rawValue.Trim().ToLowerInvariant() switch
        {
            "host" or "shared" => HnmoHostMode.Shared,
            "realm" => HnmoHostMode.Realm,
            "allinone" => HnmoHostMode.AllInOne,
            _ => throw new ArgumentException($"Unknown '--mode' value '{rawValue.Trim()}'. Supported values: 'host', 'realm', 'shared', or 'allinone'.", paramName),
        };
    }
}
