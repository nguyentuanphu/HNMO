// <copyright file="FeatureGateActionFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Linq;
using System.Net;
using HNMO.GameLogic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Declarative ASP.NET Core action filter enforcing Hub runtime feature availability (<see cref="IHubFeatureGate"/>)
/// on AdminPanel and public website API controllers without mutating persisted settings or requiring startup changes.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequiresHubFeatureAttribute : Attribute, IAsyncActionFilter
{
    private readonly string _featureId;
    private readonly bool _allowDisabledJsonOnAnonymousGet;

    /// <summary>Initializes a new instance of the <see cref="RequiresHubFeatureAttribute"/> class.</summary>
    /// <param name="featureId">Canonical Hub feature or sub-feature identifier.</param>
    /// <param name="allowDisabledJsonOnAnonymousGet">
    /// When <see langword="true"/>, anonymous <c>GET</c>/<c>HEAD</c> discovery actions return HTTP 200
    /// <c>{ v: 1, enabled: false, feature, ... }</c> instead of HTTP 403 while mutations and authorized endpoints return HTTP 403.
    /// </param>
    public RequiresHubFeatureAttribute(string featureId, bool allowDisabledJsonOnAnonymousGet = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(featureId);
        this._featureId = FeatureGateCatalog.NormalizeFeatureId(featureId) ?? featureId.Trim().ToLowerInvariant();
        this._allowDisabledJsonOnAnonymousGet = allowDisabledJsonOnAnonymousGet;
    }

    /// <summary>Gets the canonical Hub feature identifier enforced by this filter.</summary>
    public string FeatureId => this._featureId;

    /// <summary>Gets a value indicating whether anonymous disabled <c>GET</c> endpoints degrade to <c>{"enabled":false}</c>.</summary>
    public bool AllowDisabledJsonOnAnonymousGet => this._allowDisabledJsonOnAnonymousGet;

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var gate = context.HttpContext.RequestServices?.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        if (gate.IsFeatureAllowed(this._featureId)
            || (context.ActionDescriptor.EndpointMetadata?.OfType<OpenWhileClosingAttribute>().Any() == true && gate.IsFeatureClosing(this._featureId)))
        {
            await next().ConfigureAwait(false);
            return;
        }

        context.HttpContext.Response.Headers.CacheControl = "no-store";
        if (this._allowDisabledJsonOnAnonymousGet && IsAnonymousGet(context))
        {
            context.Result = new JsonResult(new
            {
                v = 1,
                enabled = false,
                feature = this._featureId,
                bank = false,
                stripe = false,
                count = 0,
                packages = Array.Empty<object>(),
                items = Array.Empty<object>(),
                events = Array.Empty<object>(),
                topUps = Array.Empty<object>(),
            });
            return;
        }

        context.Result = new ObjectResult(new
        {
            error = "feature-disabled",
            feature = this._featureId,
        })
        {
            StatusCode = (int)HttpStatusCode.Forbidden,
        };
    }

    private static bool IsAnonymousGet(ActionExecutingContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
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

        var controllerType = context.Controller.GetType();
        if (controllerType.IsDefined(typeof(AuthorizeAttribute), inherit: true)
            && !controllerType.IsDefined(typeof(AllowAnonymousAttribute), inherit: true))
        {
            return false;
        }

        return controllerType.IsDefined(typeof(AllowAnonymousAttribute), inherit: true)
            || metadata is not { Count: > 0 };
    }
}

/// <summary>
/// An action which goes on while its feature is being closed (<see cref="IHubFeatureGate.IsFeatureClosing"/>): it takes the notice
/// of a payment, or gives players back what they have. An action which begins something new never gets this mark.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OpenWhileClosingAttribute : Attribute
{
}
