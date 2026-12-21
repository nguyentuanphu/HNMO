// <copyright file="DiscordMessageFormatter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using HNMO.Interfaces;

/// <summary>
/// Formatted notification embed paired with its target routing category.
/// </summary>
/// <param name="Category">The destination category.</param>
/// <param name="Embed">The formatted embed.</param>
public sealed record DiscordFormattedNotification(DiscordChannelCategory Category, DiscordEmbed Embed);

/// <summary>
/// Formats <see cref="GameEvent"/> instances into localized Discord embeds matching spec §3.4 and §5.3.
/// </summary>
public sealed class DiscordMessageFormatter
{
    private readonly CultureInfo _culture;
    private readonly DiscordRealmProfile _realm;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordMessageFormatter"/> class.
    /// </summary>
    /// <param name="culture">Target language culture.</param>
    /// <param name="realm">Target realm profile (defaults to <c>s6</c>).</param>
    public DiscordMessageFormatter(CultureInfo culture, DiscordRealmProfile? realm = null)
    {
        this._culture = culture;
        this._realm = realm ?? DiscordRealmProfile.ForSeason(HnmoSeasonInstance.SeasonSix);
    }

    /// <summary>
    /// Builds the footer text for an optional server name using the realm profile.
    /// </summary>
    /// <param name="serverName">Game server display name, or <see langword="null"/>.</param>
    /// <returns>The footer text, or <see langword="null"/>.</returns>
    public string? FormatFooter(string? serverName) =>
        this._realm.FormatFooter(serverName, DiscordLocalization.Get("ServerFooter", this._culture));

    /// <summary>
    /// Formats a game event into a category-tagged embed, or <see langword="null"/> when the event does not produce a notification.
    /// </summary>
    /// <param name="gameEvent">The game event.</param>
    /// <param name="serverName">Optional display name of the originating server.</param>
    /// <param name="castleOwnerGuildName">Optional resolved guild name for Castle Siege end events.</param>
    /// <returns>The formatted notification, or <see langword="null"/>.</returns>
    public DiscordFormattedNotification? Format(
        GameEvent gameEvent,
        string? serverName = null,
        string? castleOwnerGuildName = null)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        var footer = this.FormatFooter(serverName);

        return gameEvent switch
        {
            MiniGameEntranceOpenedEvent opened => new(
                DiscordChannelCategory.Events,
                new DiscordEmbed(
                    DiscordLocalization.Format("MiniGameEntranceOpened_Title", this._culture, this.Translate(opened.MiniGameName)),
                    DiscordLocalization.Format("MiniGameEntranceOpened_Description", this._culture, DiscordMarkdown.RelativeTimestamp(opened.EnterEndsAtUtc)),
                    DiscordMarkdown.EventColor,
                    opened.TimestampUtc,
                    footer)),

            MiniGameStartedEvent => null,

            MiniGameEndedEvent ended when ended.WinnerName is not null => new(
                DiscordChannelCategory.Events,
                new DiscordEmbed(
                    this.Translate(ended.MiniGameName),
                    DiscordLocalization.Format("MiniGameWon_Description", this._culture, DiscordMarkdown.Escape(ended.WinnerName), $"{this.Translate(ended.MiniGameName)} {ended.GameLevel}"),
                    DiscordMarkdown.EventColor,
                    ended.TimestampUtc,
                    footer)),

            MiniGameEndedEvent => null,

            InvasionStartedEvent started => new(
                DiscordChannelCategory.Events,
                new DiscordEmbed(
                    started.InvasionName,
                    DiscordLocalization.Format("InvasionStarted_Description", this._culture, string.Join(", ", started.MapNames.Select(m => DiscordMarkdown.Escape(this.Translate(m))))),
                    DiscordMarkdown.EventColor,
                    started.TimestampUtc,
                    footer)),

            InvasionEndedEvent ended => new(
                DiscordChannelCategory.Events,
                new DiscordEmbed(
                    ended.InvasionName,
                    DiscordLocalization.Get("InvasionEnded_Description", this._culture),
                    DiscordMarkdown.EventColor,
                    ended.TimestampUtc,
                    footer)),

            CastleSiegeStateChangedEvent siege => this.FormatCastleSiege(siege, castleOwnerGuildName, footer),

            MonsterItemDroppedEvent drop => new(
                DiscordChannelCategory.WorldNews,
                new DiscordEmbed(
                    DiscordLocalization.Get("ItemDropped_Title", this._culture),
                    DiscordLocalization.Format(
                        "ItemDropped_Description",
                        this._culture,
                        DiscordMarkdown.Escape(drop.KillerName),
                        this.FormatItemLabel(drop),
                        DiscordMarkdown.Escape(this.Translate(drop.MonsterName)),
                        DiscordMarkdown.Escape(this.Translate(drop.MapName))),
                    DiscordMarkdown.RareDropColor,
                    drop.TimestampUtc,
                    footer)),

            BossKilledEvent boss => new(
                DiscordChannelCategory.WorldNews,
                new DiscordEmbed(
                    DiscordLocalization.Get("BossKilled_Title", this._culture),
                    DiscordLocalization.Format(
                        "BossKilled_Description",
                        this._culture,
                        DiscordMarkdown.Escape(boss.KillerName),
                        DiscordMarkdown.Escape(this.Translate(boss.MonsterName)),
                        DiscordMarkdown.Escape(this.Translate(boss.MapName))),
                    DiscordMarkdown.BossKillColor,
                    boss.TimestampUtc,
                    footer)),

            CharacterLevelMilestoneEvent milestone => new(
                DiscordChannelCategory.WorldNews,
                new DiscordEmbed(
                    DiscordLocalization.Get("LevelMilestone_Title", this._culture),
                    DiscordLocalization.Format(
                        milestone.IsMasterLevel ? "MasterLevelMilestone_Description" : "LevelMilestone_Description",
                        this._culture,
                        DiscordMarkdown.Escape(milestone.CharacterName),
                        this.Translate(milestone.CharacterClassName),
                        milestone.Level),
                    DiscordMarkdown.MilestoneColor,
                    milestone.TimestampUtc,
                    footer)),

            WorldBossAnnouncedEvent wb => this.FormatWorldBoss(wb, footer),

            CommunityHighlightEvent highlight => new(
                DiscordChannelCategory.WorldNews,
                new DiscordEmbed(
                    DiscordLocalization.Get("CommunityHighlight_Title", this._culture),
                    DiscordLocalization.IsVietnamese(this._culture) ? highlight.TextVi : highlight.TextEn,
                    highlight.Kind switch
                    {
                        "RareDrop" => DiscordMarkdown.RareDropColor,
                        "WorldBossKill" => DiscordMarkdown.BossKillColor,
                        _ => DiscordMarkdown.MilestoneColor,
                    },
                    highlight.TimestampUtc,
                    footer)),

            GlobalNoticeEvent notice => new(
                DiscordChannelCategory.Notices,
                new DiscordEmbed(
                    DiscordLocalization.Get("GlobalNotice_Title", this._culture),
                    DiscordMarkdown.Escape(notice.Message.TrimStart('!')),
                    DiscordMarkdown.NoticeColor,
                    notice.TimestampUtc,
                    footer)),

            _ => null,
        };
    }

    private DiscordFormattedNotification? FormatCastleSiege(CastleSiegeStateChangedEvent siege, string? ownerGuildName, string? footer)
    {
        var description = siege.State switch
        {
            "RegisterGuild" => DiscordLocalization.Format("CastleSiegeRegistration_Description", this._culture, DiscordMarkdown.FullTimestamp(siege.StateEndsAtUtc)),
            "Ready" => DiscordLocalization.Format("CastleSiegeReady_Description", this._culture, DiscordMarkdown.RelativeTimestamp(siege.StateEndsAtUtc)),
            "Start" => DiscordLocalization.Format("CastleSiegeStarted_Description", this._culture, DiscordMarkdown.RelativeTimestamp(siege.StateEndsAtUtc)),
            "End" when !string.IsNullOrEmpty(ownerGuildName) => DiscordLocalization.Format("CastleSiegeEndedWithOwner_Description", this._culture, DiscordMarkdown.Escape(ownerGuildName)),
            "End" => DiscordLocalization.Get("CastleSiegeEndedWithoutOwner_Description", this._culture),
            _ => null,
        };

        if (description is null)
        {
            return null;
        }

        return new DiscordFormattedNotification(
            DiscordChannelCategory.CastleSiege,
            new DiscordEmbed(
                DiscordLocalization.Get("CastleSiege_Title", this._culture),
                description,
                DiscordMarkdown.CastleSiegeColor,
                siege.TimestampUtc,
                footer));
    }

    private DiscordFormattedNotification FormatWorldBoss(WorldBossAnnouncedEvent wb, string? footer)
    {
        var isVi = DiscordLocalization.IsVietnamese(this._culture);
        var title = isVi ? wb.BossNameVi : wb.BossNameEn;
        var text = isVi ? wb.TextVi : wb.TextEn;
        if (string.Equals(wb.Phase, "soon", StringComparison.Ordinal))
        {
            text = $"{text} ({DiscordMarkdown.RelativeTimestamp(wb.AtUtc)})";
        }

        var color = string.Equals(wb.Phase, "kill", StringComparison.Ordinal)
            ? DiscordMarkdown.BossKillColor
            : DiscordMarkdown.EventColor;

        return new DiscordFormattedNotification(
            DiscordChannelCategory.Events,
            new DiscordEmbed(title, text, color, wb.TimestampUtc, footer));
    }

    private string FormatItemLabel(MonsterItemDroppedEvent drop)
    {
        var parts = new List<string>(4);
        if (drop.IsExcellent)
        {
            parts.Add(DiscordLocalization.Get("ItemQuality_Excellent", this._culture));
        }

        if (drop.IsAncient)
        {
            parts.Add(DiscordLocalization.Get("ItemQuality_Ancient", this._culture));
        }

        parts.Add(DiscordMarkdown.Escape(this.Translate(drop.ItemName)));
        if (drop.ItemLevel > 0)
        {
            parts.Add($"+{drop.ItemLevel}");
        }

        return string.Join(' ', parts);
    }

    private string Translate(string localizedValue) =>
        new LocalizedString(localizedValue).GetTranslation(this._culture) ?? localizedValue;
}
