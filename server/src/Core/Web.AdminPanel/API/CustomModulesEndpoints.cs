// <copyright file="CustomModulesEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Security.Claims;
using HNMO.GameLogic;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Maps read-only custom module client-slice and host-only hot-reload endpoints.</summary>
public static class CustomModulesEndpoints
{
    /// <summary>Maps <see cref="HnmoWebRoutes.CustomModulesClientSlice"/> and <see cref="HnmoWebRoutes.CustomModulesHostReload"/>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapCustomModulesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(HnmoWebRoutes.CustomModulesClientSlice, HandleGetClientSlice).AllowAnonymous();
        endpoints.MapPost(HnmoWebRoutes.CustomModulesHostReload, HandleHostReload).RequireAuthorization();
        return endpoints;
    }

    private static IResult HandleGetClientSlice(HttpContext httpContext, string? realm)
    {
        var manager = httpContext.RequestServices.GetService<CustomModuleBundleManager>();
        var realmContext = httpContext.RequestServices.GetService<AdminPanelRealmContext>();
        var key = !string.IsNullOrWhiteSpace(realm)
            ? realm.Trim().ToLowerInvariant()
            : realmContext?.SeasonKey ?? SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix);
        var slice = CustomModuleReloadFacade.BuildClientSliceForRealm(key, manager, DateTime.UtcNow);
        return Results.Ok(slice);
    }

    private static IResult HandleHostReload(HttpContext httpContext, HostReloadRequest request)
    {
        var user = httpContext.User;
        var isAuthenticated = user.Identity?.IsAuthenticated is true;
        var isAdmin = isAuthenticated
            && user.FindAll(ClaimTypes.Role)
                .SelectMany(c => AdminRoles.GetEffectiveRoles(c.Value))
                .Contains(nameof(AdminRole.Administrator), StringComparer.OrdinalIgnoreCase);
        var isVietnamese = httpContext.Request.Headers.AcceptLanguage.ToString().StartsWith("vi", StringComparison.OrdinalIgnoreCase);
        var caller = new CustomModuleReloadCaller(isAuthenticated, isAdmin, user.Identity?.Name ?? string.Empty, isVietnamese);

        var gameContext = httpContext.RequestServices.GetService<GameContext>();
        if (gameContext is null)
        {
            return Results.Json(
                new { ok = false, error = caller.Vietnamese ? "Bối cảnh trò chơi chưa được cấu hình." : "Game context is not configured." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (string.IsNullOrWhiteSpace(request.EnvelopePath)
            || string.IsNullOrWhiteSpace(request.SignaturePath)
            || string.IsNullOrWhiteSpace(request.PublicKeyPath)
            || string.IsNullOrWhiteSpace(request.ExpectedHostId))
        {
            return Results.BadRequest(new { ok = false, error = caller.Vietnamese ? "Thiếu đường dẫn gói mô-đun đã ký." : "Missing signed custom module file paths." });
        }

        var result = CustomModuleReloadFacade.ReloadForHost(
            caller,
            gameContext,
            request.EnvelopePath,
            request.SignaturePath,
            request.PublicKeyPath,
            request.ExpectedHostId,
            request.Config,
            request.ClassicAllowedMonsters);
        return result.IsValid ? Results.Ok(result) : Results.BadRequest(result);
    }

    private sealed record HostReloadRequest(
        string? EnvelopePath,
        string? SignaturePath,
        string? PublicKeyPath,
        string? ExpectedHostId,
        CustomModuleBundleConfig? Config,
        IReadOnlySet<short>? ClassicAllowedMonsters);
}
