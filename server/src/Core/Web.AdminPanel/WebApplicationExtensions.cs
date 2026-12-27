// <copyright file="WebApplicationExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

using System.Globalization;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Mcp;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Service registration and middleware pipeline for the Admin Panel (§5.6, §6).</summary>
public static class WebApplicationExtensions
{
    /// <summary>Registers Admin Panel authentication, authorization policies, operations, MCP, and Razor components.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddAdminPanel(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddAdminOperations(configuration);
        services.AddAdminPanelMcp(configuration);
        services.AddSingleton<SignInTicketService>();
        services.AddSingleton<ApiKeyRegistry>();
        services.AddSingleton<OnlinePlayerHistory>();
        services.AddSingleton<ConfigurationSearchIndexCache>();
        services.AddScoped<AdminLoginService>();
        services.AddScoped<AdminLoginWorkflow>();

        services.AddControllers(options => options.Filters.Add<AdminOperationExceptionFilter>());
        services.AddRazorComponents().AddInteractiveServerComponents();
        return services;
    }

    /// <summary>Configures Admin Panel middleware, localization (EN+VI), auth endpoints, and Blazor components.</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The web application.</returns>
    public static WebApplication MapAdminPanel(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var supportedCultures = new[] { new CultureInfo("en"), new CultureInfo("vi") };
        app.UseRequestLocalization(new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture("en"),
            SupportedCultures = supportedCultures,
            SupportedUICultures = supportedCultures,
        });

        app.UseMiddleware<WebsitePrefixMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        app.MapStaticAssets();
        app.MapAdminAuthEndpoints();
        app.MapItemIconEndpoints();
        app.MapAdminPanelMcp();
        app.MapControllers();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        return app;
    }
}
