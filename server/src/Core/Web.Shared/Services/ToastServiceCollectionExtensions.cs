// <copyright file="ToastServiceCollectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using Microsoft.Extensions.DependencyInjection;

/// <summary>DI registration extensions for <see cref="IToastService"/>.</summary>
public static class ToastServiceCollectionExtensions
{
    /// <summary>Registers scoped <see cref="ToastService"/> and <see cref="IToastService"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddToasts(this IServiceCollection services)
    {
        services.AddScoped<ToastService>();
        services.AddScoped<IToastService>(sp => sp.GetRequiredService<ToastService>());
        return services;
    }
}
