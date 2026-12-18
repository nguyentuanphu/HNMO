// <copyright file="HostVsPlayerAuthGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>
/// Enforces strict separation between host AdminPanel Hub credentials/assertions and player authentication flows
/// (game login and website player portal). Any Hub relay assertion (<c>purpose: "admin"</c>, <c>typ: "hnmo-admin-oidc-v1"</c>),
/// signed Hub host-link receipt, or host Hub account token MUST be refused if presented to a player endpoint.
/// </summary>
public static class HostVsPlayerAuthGuard
{
    private const int MaxInspectLength = 16384;

    /// <summary>
    /// Determines whether <paramref name="credentialOrToken"/> represents a Hub admin relay assertion,
    /// signed host-link receipt, or Hub host account token that must be rejected by player authentication flows.
    /// </summary>
    /// <param name="credentialOrToken">Raw credential, ticket, ID token, or authorization token.</param>
    /// <param name="developerHubStateFile">Optional path to <c>save/developer-hub.json</c> to cross-check persisted host tokens.</param>
    /// <param name="reason">Outputs a safe diagnostic refusal reason (without echoing the credential).</param>
    /// <returns><see langword="true"/> if player login must refuse this credential; otherwise <see langword="false"/>.</returns>
    public static bool IsRejectedForPlayerLogin(
        string? credentialOrToken,
        string? developerHubStateFile,
        out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(credentialOrToken))
        {
            return false;
        }

        var value = credentialOrToken.Trim();
        if (value.Length > MaxInspectLength)
        {
            return false;
        }

        if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            value = value[7..].Trim();
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
        }

        // Reject if it matches the currently stored host Hub account token on disk.
        var persistedToken = HostAccountLinkStore.TryReadAccountToken(developerHubStateFile);
        if (!string.IsNullOrEmpty(persistedToken)
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(value),
                Encoding.UTF8.GetBytes(persistedToken)))
        {
            reason = "Hub host account token is restricted to host administration.";
            return true;
        }

        // Reject known HNMO Hub token prefixes/domain markers.
        if (value.Contains("hnmo-admin-oidc-v1", StringComparison.OrdinalIgnoreCase)
            || value.Contains("HNMO-HOST-LINK-V1", StringComparison.Ordinal))
        {
            reason = "HNMO Hub host assertion marker is invalid for player authentication.";
            return true;
        }

        // Direct JSON object ({ ... })
        if (value.StartsWith('{'))
        {
            if (TryInspectJsonBytes(Encoding.UTF8.GetBytes(value), out reason))
            {
                return true;
            }
        }

        // Dot-delimited tokens (JWT: header.claims.sig, or signed assertion: payloadB64.sigB64)
        var dotIndex = value.IndexOf('.');
        if (dotIndex > 0)
        {
            var parts = value.Split('.', 4, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < Math.Min(parts.Length, 2); i++)
            {
                if (TryDecodeBase64OrBase64Url(parts[i], out var segmentBytes)
                    && TryInspectJsonBytes(segmentBytes, out reason))
                {
                    return true;
                }
            }
        }

        // Standalone Base64 / Base64Url JSON payload
        if (value.Length >= 16
            && TryDecodeBase64OrBase64Url(value, out var decodedBytes)
            && TryInspectJsonBytes(decodedBytes, out reason))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Inspects parsed JSON claims (for example from a token or tokeninfo endpoint) and returns
    /// <see langword="true"/> when they belong to HNMO Hub host administration rather than a player session.
    /// </summary>
    /// <param name="root">Parsed JSON object element.</param>
    /// <param name="reason">Outputs refusal reason when rejected.</param>
    /// <returns><see langword="true"/> if claims represent Hub host/admin authorization.</returns>
    public static bool IsAdminJsonClaims(JsonElement root, out string reason)
    {
        reason = string.Empty;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (TryGetString(root, "purpose", out var purpose)
            && (string.Equals(purpose, "admin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(purpose, "hnmo-admin-oidc-relay", StringComparison.OrdinalIgnoreCase)
                || string.Equals(purpose, "hnmo-host-link", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "Credentials with admin/host-link purpose cannot authenticate players.";
            return true;
        }

        if (TryGetString(root, "typ", out var typ)
            && (string.Equals(typ, "hnmo-admin-oidc-v1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(typ, "hnmo-admin-oidc-relay", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "Admin OIDC relay assertion cannot authenticate players.";
            return true;
        }

        if (TryGetString(root, "iss", out var iss)
            && string.Equals(iss, HostLinkVerifier.ExpectedIssuer, StringComparison.OrdinalIgnoreCase))
        {
            reason = "HNMO Hub host receipt cannot authenticate players.";
            return true;
        }

        if (root.TryGetProperty("unlimitedSeasons", out var unlimitedProp)
            && unlimitedProp.ValueKind is JsonValueKind.True or JsonValueKind.False
            && (root.TryGetProperty("machine", out _) || root.TryGetProperty("accountId", out _)))
        {
            reason = "Host link receipt claims cannot authenticate players.";
            return true;
        }

        // Hub accountToken HMAC payload / accountClaim shape (HNMO Hub accounts.mts):
        // carries accountId / authMethods / maskedEmail, never a player password or player Google id_token.
        if (TryGetString(root, "accountId", out _)
            && (root.TryGetProperty("authMethods", out _)
                || root.TryGetProperty("maskedEmail", out _)
                || root.TryGetProperty("machine", out _)))
        {
            reason = "HNMO Hub account token or claim payload cannot authenticate players.";
            return true;
        }

        if (root.TryGetProperty("accountClaim", out _))
        {
            reason = "HNMO Hub account claim cannot authenticate players.";
            return true;
        }

        // Wrapped envelope { "payload": "<base64>", "signature": "..." } or { "hostLink": { "payload": ... } }
        if (TryGetString(root, "payload", out var nestedPayload)
            && TryDecodeBase64OrBase64Url(nestedPayload, out var nestedBytes)
            && TryInspectJsonBytes(nestedBytes, out reason))
        {
            return true;
        }

        if (root.TryGetProperty("hostLink", out var hostLinkObj)
            && hostLinkObj.ValueKind == JsonValueKind.Object
            && TryGetString(hostLinkObj, "payload", out var hlPayload)
            && TryDecodeBase64OrBase64Url(hlPayload, out var hlBytes)
            && TryInspectJsonBytes(hlBytes, out reason))
        {
            return true;
        }

        return false;
    }

    private static bool TryInspectJsonBytes(ReadOnlySpan<byte> utf8, out string reason)
    {
        reason = string.Empty;
        if (utf8.IsEmpty || utf8[0] != (byte)'{')
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(utf8.ToArray());
            return IsAdminJsonClaims(doc.RootElement, out reason);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryDecodeBase64OrBase64Url(string input, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(input) || input.Length > MaxInspectLength)
        {
            return false;
        }

        var trimmed = input.Trim();
        if (trimmed.Contains('-', StringComparison.Ordinal) || trimmed.Contains('_', StringComparison.Ordinal) || (trimmed.Length % 4) != 0)
        {
            var normalized = trimmed.Replace('-', '+').Replace('_', '/');
            normalized += (normalized.Length % 4) switch
            {
                2 => "==",
                3 => "=",
                _ => string.Empty,
            };

            try
            {
                bytes = Convert.FromBase64String(normalized);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        try
        {
            bytes = Convert.FromBase64String(trimmed);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var str = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(str))
        {
            return false;
        }

        value = str;
        return true;
    }
}
