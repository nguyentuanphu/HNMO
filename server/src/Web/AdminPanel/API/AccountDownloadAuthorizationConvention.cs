// <copyright file="AccountDownloadAuthorizationConvention.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApplicationModels;

/// <summary>
/// Requires the <see cref="AdminRole.Operator"/> role for the json download of accounts, and the
/// <see cref="AdminRole.Administrator"/> role for the one of the game configuration.
/// </summary>
/// <remarks>
/// The <see cref="JsonDownloadController{T,TSerializable}"/> itself only requires a login, which is enough
/// for the game configuration. An account contains its password hash, its security code and its vault
/// password, though, and only an operator may edit accounts. The game configuration contains the settings of
/// all plug-ins, e.g. the keys of the bank webhooks, the VAPID private key and Discord webhook URLs, which only
/// an administrator may read on the plug-in pages and edit on the configuration page the download link is on.
/// </remarks>
internal sealed class AccountDownloadAuthorizationConvention : IControllerModelConvention
{
    /// <inheritdoc />
    public void Apply(ControllerModel controller)
    {
        var type = controller.ControllerType;
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(JsonDownloadController<,>))
        {
            return;
        }

        var policy = type.GenericTypeArguments[0] == typeof(Account)
            ? AdminPolicies.Operator
            : type.GenericTypeArguments[0] == typeof(GameConfiguration) ? AdminPolicies.Administrator : null;
        if (policy is null)
        {
            return;
        }

        foreach (var selector in controller.Actions.SelectMany(action => action.Selectors))
        {
            selector.EndpointMetadata.Add(new AuthorizeAttribute(policy));
        }
    }
}
