// <copyright file="DiscordPublisherOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Discord integration settings persisted in <c>appsettings.json</c> (§2.4, §2.6).</summary>
public sealed class DiscordPublisherOptions
{
    /// <summary>Gets or sets a value indicating whether Discord integration is enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the bot token.</summary>
    public string BotToken { get; set; } = string.Empty;

    /// <summary>Gets or sets the target guild ID.</summary>
    public ulong GuildId { get; set; }

    /// <summary>Gets or sets the announcement channel ID.</summary>
    public ulong AnnouncementChannelId { get; set; }
}
