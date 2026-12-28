// <copyright file="AccountDownloadAuthorizationConvention.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Authorization;

/// <summary>Applies role-specific authorization policies to generic JSON download controllers (§2.2).</summary>
public sealed class AccountDownloadAuthorizationConvention : IControllerModelConvention
{
    /// <inheritdoc />
    public void Apply(ControllerModel controller)
    {
        if (!controller.ControllerType.IsGenericType)
        {
            return;
        }

        var args = controller.ControllerType.GetGenericArguments();
        if (args.Length == 0)
        {
            return;
        }

        var entityName = args[0].Name;
        if (string.Equals(entityName, "Account", StringComparison.Ordinal))
        {
            controller.Filters.Add(new AuthorizeFilter(AdminPolicies.Operator));
        }
        else if (string.Equals(entityName, "GameConfiguration", StringComparison.Ordinal))
        {
            controller.Filters.Add(new AuthorizeFilter(AdminPolicies.Administrator));
        }
    }
}
