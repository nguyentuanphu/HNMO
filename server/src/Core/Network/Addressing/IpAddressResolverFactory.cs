// <copyright file="IpAddressResolverFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using Microsoft.Extensions.Logging;

/// <summary>
/// Builds the effective <see cref="IIpAddressResolver"/> honoring CLI flag, environment variable, persisted config, and environment defaults.
/// </summary>
public static class IpAddressResolverFactory
{
    private const string ResolveIpArgPrefix = "-resolveIP:";
    private const string ResolveIpEnvVar = "RESOLVE_IP";
    private const string EnvironmentEnvVar = "ASPNETCORE_ENVIRONMENT";

    /// <summary>Determines the effective resolver type, parameter, and whether runtime reconfiguration remains enabled.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <param name="config">Persisted resolver type and optional parameter.</param>
    /// <returns>Tuple of resolved mode, parameter, and reconfiguration flag.</returns>
    public static (IpResolverType Type, string? Parameter, bool AllowRuntimeReconfiguration) DetermineBestFittingResolver(
        string[]? args,
        (IpResolverType Type, string? Parameter)? config)
    {
        if (args is not null)
        {
            foreach (var arg in args)
            {
                if (arg is not null && arg.StartsWith(ResolveIpArgPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var value = arg[ResolveIpArgPrefix.Length..].Trim();
                    var (type, param) = ParseSetting(value);
                    return (type, param, false);
                }
            }
        }

        var envResolve = Environment.GetEnvironmentVariable(ResolveIpEnvVar);
        if (!string.IsNullOrWhiteSpace(envResolve))
        {
            var (type, param) = ParseSetting(envResolve.Trim());
            return (type, param, false);
        }

        if (config is { } configured && configured.Type != IpResolverType.Auto)
        {
            return (configured.Type, configured.Parameter, true);
        }

        var aspNetEnv = Environment.GetEnvironmentVariable(EnvironmentEnvVar);
        var defaultType = string.Equals(aspNetEnv, "Development", StringComparison.OrdinalIgnoreCase)
            ? IpResolverType.Loopback
            : IpResolverType.Public;
        return (defaultType, null, true);
    }

    /// <summary>Creates a <see cref="ConfigurableIpResolver"/> using precedence rules.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <param name="config">Persisted configuration tuple.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <returns>Configured resolver instance.</returns>
    public static ConfigurableIpResolver CreateIpResolver(
        string[]? args,
        (IpResolverType Type, string? Parameter)? config,
        ILoggerFactory? loggerFactory = null)
    {
        var (type, param, allowReconfig) = DetermineBestFittingResolver(args, config);
        return new ConfigurableIpResolver(
            type,
            param,
            loggerFactory?.CreateLogger<ConfigurableIpResolver>(),
            allowReconfig);
    }

    private static (IpResolverType Type, string? Parameter) ParseSetting(string value)
        => value.ToLowerInvariant() switch
        {
            "public" => (IpResolverType.Public, null),
            "local" => (IpResolverType.Local, null),
            "loopback" => (IpResolverType.Loopback, null),
            _ => (IpResolverType.Custom, value),
        };
}
