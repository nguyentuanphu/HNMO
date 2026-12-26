// <copyright file="RealmLog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Extensions.Logging;

/// <summary>Makes the log of a realm.</summary>
public static class RealmLog
{
    private const string Section = "Serilog";

    /// <summary>Gives each realm its own file, because the realms run at the same time.</summary>
    /// <param name="configuration">The settings of the program.</param>
    /// <param name="realm">The realm.</param>
    public static void MovePaths(IConfigurationManager configuration, RealmProfile realm)
    {
        var paths = configuration.GetSection(Section).AsEnumerable()
            .Where(x => x.Value is not null && x.Key.EndsWith(":Args:path", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(x => x.Key, x => (string?)realm.GetLogPath(x.Value!));
        configuration.AddInMemoryCollection(paths);
    }

    /// <summary>Makes the log.</summary>
    /// <param name="configuration">The settings of the program.</param>
    /// <param name="extensions">Adds more targets.</param>
    /// <param name="providers">More targets which are only known when the host is there; <c>null</c> without any.</param>
    /// <returns>The log.</returns>
    public static Logger Create(IConfiguration configuration, HostExtensions extensions, LoggerProviderCollection? providers = null)
    {
        var settings = new LoggerConfiguration().ReadFrom.Configuration(configuration).Enrich.FromLogContext();
        extensions.AddLogTargets(settings);
        if (providers is not null)
        {
            settings.WriteTo.Providers(providers);
        }

        return settings.CreateLogger();
    }
}
