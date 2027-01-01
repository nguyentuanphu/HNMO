// <copyright file="ActivityLogAdminEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Security.Claims;
using HNMO.GameLogic.ActivityLog;
using HNMO.Persistence.AdminAuth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Maps administrator-only HTTP endpoints backed by <see cref="ActivityLogAdminService"/>.</summary>
public static class ActivityLogAdminEndpoints
{
    /// <summary>Maps admin-only activity log settings, query, and preview-gated archive cleanup endpoints.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapActivityLogAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(HnmoWebRoutes.ActivityLogAdminSettings, HandleGetSettings).RequireAuthorization();
        endpoints.MapPut(HnmoWebRoutes.ActivityLogAdminSettings, HandleUpdateSettings).RequireAuthorization();
        endpoints.MapPost(HnmoWebRoutes.ActivityLogAdminQuery, HandleQuery).RequireAuthorization();
        endpoints.MapPost(HnmoWebRoutes.ActivityLogAdminArchivePreview, HandleArchivePreview).RequireAuthorization();
        endpoints.MapPost(HnmoWebRoutes.ActivityLogAdminArchiveCleanup, HandleArchiveCleanup).RequireAuthorization();
        return endpoints;
    }

    private static ActivityLogAdminCaller BuildCaller(HttpContext context)
    {
        var user = context.User;
        var isAuthenticated = user.Identity?.IsAuthenticated is true;
        var isAdmin = isAuthenticated
            && user.FindAll(ClaimTypes.Role)
                .SelectMany(c => AdminRoles.GetEffectiveRoles(c.Value))
                .Contains(nameof(AdminRole.Administrator), StringComparer.OrdinalIgnoreCase);
        var isVietnamese = context.Request.Headers.AcceptLanguage.ToString().StartsWith("vi", StringComparison.OrdinalIgnoreCase);
        var name = user.Identity?.Name ?? string.Empty;
        return new ActivityLogAdminCaller(isAuthenticated, isAdmin, name, isVietnamese);
    }

    private static IResult ToHttpResult(ActivityLogAdminResult result)
        => Results.Json(result, statusCode: result.Status);

    private static IResult UnavailableResult(ActivityLogAdminCaller caller)
        => Results.Json(
            new ActivityLogAdminResult
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Ok = false,
                ErrorCode = "serviceUnavailable",
                Message = caller.Vietnamese
                    ? "Dịch vụ nhật ký hoạt động chưa được cấu hình."
                    : "The activity log admin service is not configured.",
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult HandleGetSettings(HttpContext httpContext)
    {
        var caller = BuildCaller(httpContext);
        var service = httpContext.RequestServices.GetService<ActivityLogAdminService>();
        return service is null ? UnavailableResult(caller) : ToHttpResult(service.GetSettings(caller));
    }

    private static IResult HandleUpdateSettings(HttpContext httpContext, ActivityLogAdminSettingsUpdate update)
    {
        var caller = BuildCaller(httpContext);
        var service = httpContext.RequestServices.GetService<ActivityLogAdminService>();
        return service is null ? UnavailableResult(caller) : ToHttpResult(service.UpdateSettings(caller, update));
    }

    private static IResult HandleQuery(HttpContext httpContext, ActivityLogAdminFilter filter)
    {
        var caller = BuildCaller(httpContext);
        var service = httpContext.RequestServices.GetService<ActivityLogAdminService>();
        return service is null ? UnavailableResult(caller) : ToHttpResult(service.QueryEntries(caller, filter));
    }

    private static IResult HandleArchivePreview(HttpContext httpContext, ArchiveCleanupPreviewRequest request)
    {
        var caller = BuildCaller(httpContext);
        var service = httpContext.RequestServices.GetService<ActivityLogAdminService>();
        if (service is null)
        {
            return UnavailableResult(caller);
        }

        var state = httpContext.RequestServices.GetService<ActivityLogArchiveCleanupState>() ?? new ActivityLogArchiveCleanupState();
        return ToHttpResult(service.PreviewArchivedCleanup(caller, request.ThresholdDays ?? state.ThresholdDays, state));
    }

    private static IResult HandleArchiveCleanup(HttpContext httpContext, ArchiveCleanupExecuteRequest request)
    {
        var caller = BuildCaller(httpContext);
        var service = httpContext.RequestServices.GetService<ActivityLogAdminService>();
        if (service is null)
        {
            return UnavailableResult(caller);
        }

        var state = httpContext.RequestServices.GetService<ActivityLogArchiveCleanupState>() ?? new ActivityLogArchiveCleanupState();
        return ToHttpResult(service.ExecuteArchivedCleanup(caller, request.ConfirmationWord, state));
    }

    private sealed record ArchiveCleanupPreviewRequest(int? ThresholdDays);

    private sealed record ArchiveCleanupExecuteRequest(string? ConfirmationWord);
}
