// <copyright file="AccountWatchEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic.AccountWatch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Maps owner-only, non-cached HTTP endpoints for account watch (off by default and host-policy gated).
/// </summary>
public static class AccountWatchEndpoints
{
    /// <summary>Maps read-only status and quick-action endpoints for account watch.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapAccountWatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(HnmoWebRoutes.AccountWatchStatus, HandleGetStatus).RequireAuthorization();
        endpoints.MapPost(HnmoWebRoutes.AccountWatchAction, HandlePostAction).RequireAuthorization();
        return endpoints;
    }

    private static IResult HandleGetStatus(HttpContext httpContext, string? account)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        var service = httpContext.RequestServices.GetService<AccountWatchService>();
        if (service is null)
        {
            return Results.Json(
                new { ok = false, retryAfterSeconds = (int)AccountWatchService.RetryInterval.TotalSeconds, errorEn = "Account watch is currently unavailable.", errorVi = "Theo dõi tài khoản hiện chưa khả dụng." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var owner = httpContext.User.Identity?.Name;
        var (status, snapshot, errEn, errVi) = service.GetSnapshot(owner, account ?? owner);
        if (status != StatusCodes.Status200OK)
        {
            return Results.Json(
                new { ok = false, retryAfterSeconds = status == 503 ? (int)AccountWatchService.RetryInterval.TotalSeconds : (int?)null, errorEn = errEn, errorVi = errVi },
                statusCode: status);
        }

        return Results.Ok(snapshot);
    }

    private static IResult HandlePostAction(HttpContext httpContext, AccountWatchActionRequest request)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        var service = httpContext.RequestServices.GetService<AccountWatchService>();
        if (service is null)
        {
            return Results.Json(
                new { ok = false, retryAfterSeconds = (int)AccountWatchService.RetryInterval.TotalSeconds, errorEn = "Account watch is currently unavailable.", errorVi = "Theo dõi tài khoản hiện chưa khả dụng." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var owner = httpContext.User.Identity?.Name;
        var (status, snapshot, errEn, errVi) = service.ExecuteAction(owner, request.Account ?? owner, request.Action, request.LootFilterProfile);
        if (status != StatusCodes.Status200OK)
        {
            return Results.Json(
                new { ok = false, retryAfterSeconds = status == 503 ? (int)AccountWatchService.RetryInterval.TotalSeconds : (int?)null, errorEn = errEn, errorVi = errVi },
                statusCode: status);
        }

        return Results.Ok(snapshot);
    }

    private sealed record AccountWatchActionRequest(string? Account, AccountWatchActionKind Action, string? LootFilterProfile);
}
