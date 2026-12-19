// <copyright file="FeatureGateActionFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Linq;
using HNMO.GameLogic;
using HNMO.Security.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Declarative MVC action filter gating commercial AdminPanel and Website bridge endpoints against
/// <see cref="IHubFeatureGate"/> (falling back to <see cref="HubFeatureGate.Default"/> when unregistered)
/// without requiring <c>Startup.cs</c> changes.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequiresHubFeatureAttribute : Attribute, IAsyncActionFilter
{
    /// <summary>Initializes a new instance of the <see cref="RequiresHubFeatureAttribute"/> class.</summary>
    /// <param name="featureId">Canonical Hub feature or sub-feature identifier required for this controller or action.</param>
    /// <param name="allowDisabledJsonOnAnonymousGet">
    /// When <see langword="true"/>, unauthenticated public <c>GET</c> discovery actions return HTTP 200
    /// <c>{ v: 1, enabled: false, feature, events: [] }</c> instead of HTTP 403 while mutations still fail closed with 403.
    /// </param>
    public RequiresHubFeatureAttribute(string featureId, bool allowDisabledJsonOnAnonymousGet = false)
    {
        this.FeatureId = SecurityLicenseParser.NormalizeFeatureId(featureId) ?? featureId.Trim().ToLowerInvariant();
        this.AllowDisabledJsonOnAnonymousGet = allowDisabledJsonOnAnonymousGet;
    }

    /// <summary>Gets the canonical Hub feature identifier required to execute this endpoint.</summary>
    public string FeatureId { get; }

    /// <summary>Gets a value indicating whether anonymous <c>GET</c> requests receive a disabled JSON status payload instead of HTTP 403.</summary>
    public bool AllowDisabledJsonOnAnonymousGet { get; }

    /// <inheritdoc />
    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var gate = context.HttpContext.RequestServices?.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        if (gate.IsFeatureAllowed(this.FeatureId))
        {
            return next();
        }

        context.HttpContext.Response.Headers.CacheControl = "no-store";
        if (this.AllowDisabledJsonOnAnonymousGet && IsAnonymousGet(context))
        {
            context.Result = new JsonResult(new
            {
                v = 1,
                enabled = false,
                feature = this.FeatureId,
                bank = false,
                stripe = false,
                count = 0,
                packages = Array.Empty<object>(),
                items = Array.Empty<object>(),
                events = Array.Empty<object>(),
                topUps = Array.Empty<object>(),
            });
            return Task.CompletedTask;
        }

        context.Result = new ObjectResult(new { error = "feature-disabled", feature = this.FeatureId })
        {
            StatusCode = StatusCodes.Status403Forbidden,
        };
        return Task.CompletedTask;
    }

    private static bool IsAnonymousGet(ActionExecutingContext context)
    {
        if (!HttpMethods.IsGet(context.HttpContext.Request.Method))
        {
            return false;
        }

        var metadata = context.ActionDescriptor.EndpointMetadata;
        if (metadata is { Count: > 0 })
        {
            if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
            {
                return false;
            }

            if (metadata.OfType<IAllowAnonymous>().Any())
            {
                return true;
            }
        }

        return context.Controller.GetType().IsDefined(typeof(AllowAnonymousAttribute), inherit: true);
    }
}
