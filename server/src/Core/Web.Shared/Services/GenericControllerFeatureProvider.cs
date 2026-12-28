// <copyright file="GenericControllerFeatureProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Reflection;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

/// <summary>Discovers closed generic download controllers for configuration and account types (§2.1.4).</summary>
/// <param name="controllerTypes">Optional explicit closed generic controller types to register.</param>
public sealed class GenericControllerFeatureProvider(params Type[] controllerTypes) : IApplicationFeatureProvider<ControllerFeature>
{
    /// <inheritdoc />
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        foreach (var type in controllerTypes)
        {
            var typeInfo = type.GetTypeInfo();
            if (!feature.Controllers.Contains(typeInfo))
            {
                feature.Controllers.Add(typeInfo);
            }
        }
    }
}
