// <copyright file="AdminOperationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Http;

/// <summary>Resolves the current <see cref="AdminActor"/> from <see cref="IHttpContextAccessor"/>.</summary>
public sealed class AdminOperationContext(
    IHttpContextAccessor httpContextAccessor,
    AdminAuditSettings auditSettings,
    Func<Task<bool>>? anyAdminUserExists = null) : IAdminOperationContext
{
    /// <inheritdoc />
    public async ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var user = httpContext?.User;
        if (user?.Identity?.IsAuthenticated is true)
        {
            var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
            var name = user.FindFirstValue(ClaimTypes.Name) ?? "admin";
            var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var toolGroups = user.FindFirstValue(AdminToolGroups.ClaimType) ?? string.Empty;
            var permissions = ParsePermissions(user.FindFirstValue(ApiKeyAuthenticationHandler.PermissionsClaimType));
            var frontend = ResolveFrontend(httpContext);
            return new AdminActor(id, name, frontend, roles)
            {
                AllowedToolGroups = toolGroups,
                Permissions = permissions,
            };
        }

        if (auditSettings.IsDemo && anyAdminUserExists is not null)
        {
            var exists = await anyAdminUserExists().ConfigureAwait(false);
            if (auditSettings.IsOpenDemo(exists))
            {
                return new AdminActor("demo", "DemoAdmin", "panel", ["Administrator"])
                {
                    IsInitialSetup = true,
                };
            }
        }

        throw new AdminOperationException("Authentication is required.", AdminOperationErrorKind.Forbidden);
    }

    private static IReadOnlyDictionary<string, AdminPermissionLevel>? ParsePermissions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, AdminPermissionLevel>>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ResolveFrontend(HttpContext? httpContext)
    {
        var path = httpContext?.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            return "mcp";
        }

        if (path.StartsWith(ApiKeyAuthenticationDefaults.ApiPathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return "api";
        }

        return "panel";
    }
}
