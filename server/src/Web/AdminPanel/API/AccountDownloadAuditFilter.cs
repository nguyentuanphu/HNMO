// <copyright file="AccountDownloadAuditFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;
using HNMO.DataModel.Entities;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Audits every account JSON export (<c>download/Account/...</c>) through <see cref="AdminOperationExecutor"/>.
/// </summary>
internal sealed class AccountDownloadAuditFilter : IAsyncActionFilter
{
    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var controllerType = context.Controller.GetType();
        if (!controllerType.IsGenericType
            || controllerType.GetGenericTypeDefinition() != typeof(JsonDownloadController<,>)
            || controllerType.GenericTypeArguments[0] != typeof(Account))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var services = context.HttpContext.RequestServices;
        var executor = services.GetService<AdminOperationExecutor>()
            ?? throw new InvalidOperationException("Admin operation executor is not configured; refusing unaudited account export.");

        var objectId = context.ActionArguments.TryGetValue("objectId", out var rawId) && rawId is Guid id
            ? id
            : Guid.Empty;
        var realm = AdminPanelSeason.Of(services);

        await executor.ExecuteAsync(
            AdminRoles.Administrator,
            "account_json_export",
            new
            {
                realm,
                entityType = nameof(Account),
                entityId = objectId == Guid.Empty ? null : objectId.ToString("D"),
            },
            async _ =>
            {
                var executed = await next().ConfigureAwait(false);
                if (executed.Exception is not null && !executed.ExceptionHandled)
                {
                    ExceptionDispatchInfo.Capture(executed.Exception).Throw();
                }

                var statusCode = executed.Result switch
                {
                    FileResult => StatusCodes.Status200OK,
                    ObjectResult obj when obj.StatusCode.HasValue => obj.StatusCode.Value,
                    IStatusCodeActionResult statusResult when statusResult.StatusCode.HasValue => statusResult.StatusCode.Value,
                    _ => context.HttpContext.Response.StatusCode,
                };

                return new JsonObject
                {
                    ["exported"] = executed.Result is FileResult,
                    ["statusCode"] = statusCode,
                };
            },
            context.HttpContext.RequestAborted,
            succeeded: result => result["exported"]?.GetValue<bool>() is true).ConfigureAwait(false);
    }
}
