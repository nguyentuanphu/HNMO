// <copyright file="DaprInternalTokenAuthorizationFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Dapr.Common;

using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Authenticates Dapr sidecar invocations against <c>APP_API_TOKEN</c> using the <c>dapr-api-token</c> header.
/// </summary>
public sealed class DaprInternalTokenAuthorizationFilter : IAuthorizationFilter
{
    private readonly byte[]? _tokenHash;

    /// <summary>
    /// Initializes a new instance of the <see cref="DaprInternalTokenAuthorizationFilter"/> class.
    /// </summary>
    /// <param name="configuration">The host configuration containing <c>APP_API_TOKEN</c>.</param>
    public DaprInternalTokenAuthorizationFilter(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var token = configuration["APP_API_TOKEN"];
        this._tokenHash = string.IsNullOrWhiteSpace(token)
            ? null
            : SHA256.HashData(Encoding.UTF8.GetBytes(token));
    }

    /// <inheritdoc />
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var supplied = context.HttpContext.Request.Headers["dapr-api-token"];
        if (this._tokenHash is null
            || supplied.Count != 1
            || string.IsNullOrEmpty(supplied[0])
            || !CryptographicOperations.FixedTimeEquals(
                this._tokenHash,
                SHA256.HashData(Encoding.UTF8.GetBytes(supplied[0]!))))
        {
            // Missing configuration also fails closed. Never return or log either credential.
            context.Result = new UnauthorizedResult();
        }
    }
}
