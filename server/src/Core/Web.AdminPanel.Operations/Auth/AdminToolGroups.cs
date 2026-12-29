// <copyright file="AdminToolGroups.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>Validates and evaluates per-API-key MCP tool-group allowlists (§2.3).</summary>
public static class AdminToolGroups
{
    /// <summary>Sentinel value denying all MCP tools.</summary>
    public const string DenyAllSentinel = "none";

    /// <summary>Gets the claim type storing the allowed MCP tool-group patterns.</summary>
    public static string ClaimType => "hnmo:allowed-mcp-tools";

    /// <summary>Returns whether <paramref name="value"/> has valid tool-group grammar.</summary>
    /// <param name="value">The raw allowlist string.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, DenyAllSentinel, StringComparison.Ordinal))
        {
            return true;
        }

        if (trimmed.Length > 1000)
        {
            return false;
        }

        foreach (var rawToken in trimmed.Split(','))
        {
            var token = rawToken.Trim();
            if (token.EndsWith("_*", StringComparison.Ordinal))
            {
                token = token[..^1];
            }

            if (token.Length < 3 || !token.Contains('_', StringComparison.Ordinal) || token[0] is < 'a' or > 'z')
            {
                return false;
            }

            foreach (var ch in token)
            {
                if (ch is not ((>= 'a' and <= 'z') or '_'))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Returns whether <paramref name="tool"/> is permitted for an API key allowlist, denying all when empty.</summary>
    /// <param name="value">The raw API key allowlist string.</param>
    /// <param name="tool">The MCP tool name.</param>
    /// <returns><c>true</c> if explicitly allowed; <c>false</c> when empty, invalid, or unmatched.</returns>
    public static bool AllowsForApiKey(string? value, string tool)
        => !string.IsNullOrWhiteSpace(value) && Allows(value, tool);

    /// <summary>Returns whether <paramref name="tool"/> is permitted by <paramref name="value"/>.</summary>
    /// <param name="value">The raw allowlist string.</param>
    /// <param name="tool">The MCP tool name.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool Allows(string? value, string tool)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, DenyAllSentinel, StringComparison.Ordinal) || !IsValid(trimmed))
        {
            return false;
        }

        foreach (var rawToken in trimmed.Split(','))
        {
            var token = rawToken.Trim();
            if (token.EndsWith("_*", StringComparison.Ordinal))
            {
                var prefix = token[..^1];
                if (tool.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            else if (string.Equals(token, tool, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
