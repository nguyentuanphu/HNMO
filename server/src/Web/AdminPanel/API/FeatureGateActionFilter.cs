// <copyright file="FeatureGateActionFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Net;
using HNMO.GameLogic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Declarative ASP.NET Core action filter enforcing Hub runtime feature availability (<see cref="IHubFeatureGate"/>)
/// on AdminPanel and public website API controllers without touching excluded controllers.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequiresHubFeatureAttribute : Attribute, IAsyncActionFilter
{
    private readonly string _featureId;
    private readonly bool _allowDisabledJsonOnAnonymousGet;

    /// <summary>Initializes a new instance of the <see cref="RequiresHubFeatureAttribute"/> class.</summary>
    /// <param name="featureId">Canonical Hub feature or sub-feature identifier.</param>
    /// <param name="allowDisabledJsonOnAnonymousGet">
    /// When <see langword="true"/>, <c>GET</c>/<c>HEAD</c> requests return HTTP 200 <c>{"v":1,"enabled":false}</c>
    /// instead of HTTP 403 so public website polls degrade gracefully.
    /// </param>
    public RequiresHubFeatureAttribute(string featureId, bool allowDisabledJsonOnAnonymousGet = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(featureId);
        this._featureId = FeatureGateCatalog.NormalizeFeatureId(featureId) ?? featureId.Trim();
        this._allowDisabledJsonOnAnonymousGet = allowDisabledJsonOnAnonymousGet;
    }

    /// <summary>Gets the canonical Hub feature identifier enforced by this filter.</summary>
    public string FeatureId => this._featureId;

    /// <summary>Gets a value indicating whether disabled <c>GET</c> endpoints degrade to <c>{"enabled":false}</c>.</summary>
    public bool AllowDisabledJsonOnAnonymousGet => this._allowDisabledJsonOnAnonymousGet;

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var gate = context.HttpContext.RequestServices?.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        if (gate.IsFeatureAllowed(this._featureId))
        {
            await next().ConfigureAwait(false);
            return;
        }

        context.HttpContext.Response.Headers.CacheControl = "no-store";
        if (this._allowDisabledJsonOnAnonymousGet
            && (HttpMethods.IsGet(context.HttpContext.Request.Method) || HttpMethods.IsHead(context.HttpContext.Request.Method)))
        {
            context.Result = new ContentResult
            {
                StatusCode = (int)HttpStatusCode.OK,
                ContentType = "application/json",
                Content = "{\"v\":1,\"enabled\":false}",
            };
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
}
