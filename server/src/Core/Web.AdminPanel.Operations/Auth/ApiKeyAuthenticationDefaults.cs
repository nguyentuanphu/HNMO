// <copyright file="ApiKeyAuthenticationDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>Constants for Admin Panel API-key authentication.</summary>
public static class ApiKeyAuthenticationDefaults
{
    /// <summary>The API-key authentication scheme name.</summary>
    internal const string AuthenticationScheme = "HNMO.ApiKey";

    /// <summary>Combined cookie and API-key authentication schemes.</summary>
    internal const string ApiSchemes = "Cookies,HNMO.ApiKey";

    /// <summary>Gets the API-key header name.</summary>
    public static string HeaderName => "X-Api-Key";

    /// <summary>Gets the Authorization header scheme name.</summary>
    public static string AuthorizationHeaderScheme => "Bearer";

    /// <summary>Gets the client name claim type.</summary>
    public static string ClientNameClaimType => "hnmo:api-client";

    /// <summary>Gets the client ID claim type.</summary>
    public static string ClientIdClaimType => "hnmo:api-client-id";

    /// <summary>Gets the REST API path prefix.</summary>
    public static string ApiPathPrefix => "/api";

    /// <summary>Gets the minimum accepted API-key length.</summary>
    public static int MinimumKeyLength => 32;
}
