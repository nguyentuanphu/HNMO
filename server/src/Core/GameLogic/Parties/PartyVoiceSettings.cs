// <copyright file="PartyVoiceSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Parties;

/// <summary>Host settings for peer-to-peer party voice signaling (off by default; no TURN/relay supported).</summary>
public sealed class PartyVoiceSettings
{
    /// <summary>Gets or sets a value indicating whether party voice signaling is enabled (off by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the configured STUN server URLs (empty means LAN only; <c>turn:</c>/<c>turns:</c> entries are stripped).</summary>
    public List<string> StunUrls { get; set; } = [];

    /// <summary>Returns deduplicated <c>stun:</c> URLs with any <c>turn:</c>, <c>turns:</c>, or non-STUN entries stripped.</summary>
    /// <param name="urls">The raw configured URLs.</param>
    /// <returns>The sanitized deduplicated list of <c>stun:</c> URLs.</returns>
    public static IReadOnlyList<string> SanitizeStunUrls(IEnumerable<string>? urls)
    {
        if (urls is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var raw in urls)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (!trimmed.StartsWith("stun:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }
}
