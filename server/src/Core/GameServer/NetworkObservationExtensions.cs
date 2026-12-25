// <copyright file="NetworkObservationExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using HNMO.Network.Analyzer;
using HNMO.Network.Analyzer.Archive;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Adds what is needed to observe connections.</summary>
public static class NetworkObservationExtensions
{
    /// <summary>Adds the analyzers, the live capture and the archive.</summary>
    /// <param name="services">The services.</param>
    /// <param name="configuration">The settings of the server.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddNetworkObservation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<NetworkObservationOptions>().Configure(options => configuration.GetSection(NetworkObservationOptions.SectionName).Bind(options));
        return services
            .AddSingleton<PacketAnalyzerProvider>()
            .AddSingleton<IPacketCaptureService, PacketCaptureService>()
            .AddSingleton<IPacketArchive, PacketArchive>();
    }
}
