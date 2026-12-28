// <copyright file="CircuitConnectionStateExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map;

using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection;

/// <summary>DI registration extensions for <see cref="CircuitConnectionState"/>.</summary>
public static class CircuitConnectionStateExtensions
{
    /// <summary>Registers scoped <see cref="CircuitConnectionState"/> as a <see cref="CircuitHandler"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddCircuitConnectionState(this IServiceCollection services)
    {
        services.AddScoped<CircuitConnectionState>();
        services.AddScoped<CircuitHandler>(sp => sp.GetRequiredService<CircuitConnectionState>());
        return services;
    }
}
