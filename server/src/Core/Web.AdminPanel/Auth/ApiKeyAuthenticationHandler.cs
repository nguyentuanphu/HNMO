// <copyright file="ApiKeyAuthenticationHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using HNMO.Persistence.AdminAuth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>Authenticates requests carrying <c>X-Api-Key</c> or <c>Authorization: Bearer</c> (§2.4).</summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IApiKeyRegistry registry)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>Claim type storing serialized fine-grained RBAC permissions for an API key.</summary>
    public const string PermissionsClaimType = "hnmo:permissions";

    /// <inheritdoc />
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? presentedKey = null;
        if (this.Request.Headers.TryGetValue(ApiKeyAuthenticationDefaults.HeaderName, out var headerValues))
        {
            presentedKey = headerValues.ToString();
        }
        else if (this.Request.Headers.Authorization.ToString() is { Length: > 0 } authHeader
                 && authHeader.StartsWith(ApiKeyAuthenticationDefaults.AuthorizationHeaderScheme + " ", StringComparison.OrdinalIgnoreCase))
        {
            presentedKey = authHeader[(ApiKeyAuthenticationDefaults.AuthorizationHeaderScheme.Length + 1)..].Trim();
        }

        if (string.IsNullOrWhiteSpace(presentedKey))
        {
            return AuthenticateResult.NoResult();
        }

        var client = await registry.FindAsync(presentedKey).ConfigureAwait(false);
        if (client is null)
        {
            return AuthenticateResult.Fail("Invalid or disabled API key.");
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, client.Id.ToString()),
            new(ClaimTypes.Name, client.Name),
            new(ApiKeyAuthenticationDefaults.ClientNameClaimType, client.Name),
            new(ApiKeyAuthenticationDefaults.ClientIdClaimType, client.Id.ToString()),
            new(AdminToolGroups.ClaimType, client.AllowedToolGroups),
        };

        if (client.Permissions is { Count: > 0 })
        {
            claims.Add(new(PermissionsClaimType, JsonSerializer.Serialize(client.Permissions)));
        }

        foreach (var role in client.Roles.SelectMany(AdminRoles.GetEffectiveRoles).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            claims.Add(new(ClaimTypes.Role, role));
        }

        var identity = new ClaimsIdentity(claims, this.Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), this.Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }
}
