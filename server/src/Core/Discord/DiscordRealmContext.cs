// <copyright file="DiscordRealmContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.IO;
using HNMO.Interfaces;

/// <summary>Multi-realm provider keys, labels, and layout path resolution (§5.12).</summary>
public sealed class DiscordRealmContext
{
    /// <summary>Initializes a new instance of the <see cref="DiscordRealmContext"/> class.</summary>
    /// <param name="season">The realm key (<c>null</c>, <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    public DiscordRealmContext(string? season = null)
    {
        this.Season = HnmoSeasonInstance.Normalize(season);
        this.SeasonLabel = this.Season switch
        {
            "s9" => "S9",
            "arena" => "Arena",
            "classic" => "Classic",
            _ => string.Empty,
        };
        this.BindingProvider = string.IsNullOrEmpty(this.SeasonLabel)
            ? "discord"
            : $"discord:{this.Season}";
        this.BotDescription = string.IsNullOrEmpty(this.SeasonLabel)
            ? "Discord Bot"
            : $"Discord Bot [{this.SeasonLabel}]";
    }

    /// <summary>Gets the normalized season key.</summary>
    public string Season { get; }

    /// <summary>Gets the display season label (<c>""</c> for <c>s6</c>).</summary>
    public string SeasonLabel { get; }

    /// <summary>Gets the <c>GuildChatBinding.Provider</c> discriminator.</summary>
    public string BindingProvider { get; }

    /// <summary>Gets the <c>AccountExternalLink.Provider</c> discriminator (<c>"discord"</c>).</summary>
    public string AccountProvider => "discord";

    /// <summary>Gets the <c>DiscordBot.Description</c> string.</summary>
    public string BotDescription { get; }

    /// <summary>Gets the <c>DiscordIntegration.Description</c> string (<c>"Discord Bot"</c>).</summary>
    public string IntegrationDescription => "Discord Bot";

    /// <summary>Formats the realm-aware status embed title (§5.12).</summary>
    /// <param name="baseTitle">Localized base status title.</param>
    /// <returns>The status title.</returns>
    public string FormatStatusTitle(string baseTitle)
        => string.IsNullOrEmpty(this.SeasonLabel) ? baseTitle : $"{baseTitle} [{this.SeasonLabel}]";

    /// <summary>Formats the realm-aware presence suffix (§5.12).</summary>
    /// <param name="basePresence">Localized base presence text.</param>
    /// <returns>The presence text.</returns>
    public string FormatPresence(string basePresence)
        => string.IsNullOrEmpty(this.SeasonLabel) ? basePresence : $"{basePresence} [{this.SeasonLabel}]";

    /// <summary>Resolves <paramref name="layoutFile"/> checking the realm-specific subdirectory first (§5.12).</summary>
    /// <param name="layoutFile">The configured layout file path.</param>
    /// <returns>The path to load, or <c>null</c> when <paramref name="layoutFile"/> is blank.</returns>
    public string? ResolveLayoutPath(string? layoutFile)
    {
        if (string.IsNullOrWhiteSpace(layoutFile))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(this.SeasonLabel))
        {
            var dir = Path.GetDirectoryName(layoutFile) ?? string.Empty;
            var file = Path.GetFileName(layoutFile);
            var realmPath = Path.Combine(dir, this.Season, file);
            if (File.Exists(realmPath))
            {
                return realmPath;
            }
        }

        return layoutFile;
    }
}
