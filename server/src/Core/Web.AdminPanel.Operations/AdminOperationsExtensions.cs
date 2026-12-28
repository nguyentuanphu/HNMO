// <copyright file="AdminOperationsExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Service registration helpers for <c>HNMO.Core.Web.AdminPanel.Operations</c>.</summary>
public static class AdminOperationsExtensions
{
    /// <summary>Registers core admin operation services, confirmation store, and executor.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddAdminOperations(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var writeSettings = new AdminWriteSettings();
        configuration.GetSection("AdminPanel:Write").Bind(writeSettings);

        var auditSettings = new AdminAuditSettings();
        configuration.GetSection("AdminPanel:Audit").Bind(auditSettings);

        services.AddSingleton(writeSettings);
        services.AddSingleton(auditSettings);
        services.AddSingleton<AdminChangeConfirmation>();
        services.AddScoped<AdminOperationExecutor>();
        services.AddScoped<ServerReadOperations>();
        services.AddScoped<ServerWriteOperations>();
        services.AddScoped<AccountReadOperations>();
        services.AddScoped<AccountWriteOperations>();
        services.AddScoped<CashShopOperations>();
        services.AddScoped<ConfigurationReadOperations>();
        services.AddScoped<ConfigurationWriteOperations>();
        services.AddScoped<ContentActivationOperations>();
        services.AddScoped<ConfigurationTaskOperations>();
        services.AddScoped<GuildReadOperations>();
        services.AddScoped<MiniGameReadOperations>();
        services.AddScoped<PluginReadOperations>();
        services.AddScoped<LiveGameOperations>();
        services.AddScoped<PluginOperations>();
        services.AddScoped<CastleSiegeOperations>();
        services.AddScoped<AdminDiagnosticsOperations>();
        services.AddScoped<CharacterWriteOperations>();
        services.AddScoped<AuditRevertOperations>();
        return services;
    }
}
