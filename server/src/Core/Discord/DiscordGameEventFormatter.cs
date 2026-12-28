// <copyright file="DiscordGameEventFormatter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using HNMO.Interfaces;

/// <summary>Formats <see cref="GameEvent"/> instances into routed Discord embeds (§3.4, §5.2).</summary>
public sealed class DiscordGameEventFormatter(
    DiscordSettings settings,
    DiscordRealmContext realm,
    DiscordEventDeduplicator deduplicator,
    Func<byte, string?>? getServerName = null)
{
    /// <summary>Attempts to format <paramref name="gameEvent"/> into a routed embed.</summary>
    /// <param name="gameEvent">The game event.</param>
    /// <returns>The target category and embed, or <c>null</c> if suppressed/ignored.</returns>
    public (DiscordChannelCategory Category, DiscordEmbedPayload Embed)? TryFormat(GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);

        var lang = settings.Language;
        var footer = DiscordFormatting.BuildFooter(
            realm.SeasonLabel,
            getServerName?.Invoke(gameEvent.ServerId),
            DiscordTextCatalog.Get("ServerFooter", lang));

        if (gameEvent is MiniGameEntranceOpenedEvent or MiniGameStartedEvent or MiniGameEndedEvent or InvasionStartedEvent or InvasionEndedEvent)
        {
            if (settings.EventAnnouncingServerIds.Count > 0 && !settings.EventAnnouncingServerIds.Contains(gameEvent.ServerId))
            {
                return null;
            }
        }

        return gameEvent switch
        {
            MiniGameEntranceOpenedEvent e => this.FormatMiniGameOpened(e, lang, footer),
            MiniGameStartedEvent => null,
            MiniGameEndedEvent e => string.IsNullOrWhiteSpace(e.WinnerName)
                ? null
                : (DiscordChannelCategory.Events, new DiscordEmbedPayload(
                    DiscordTextCatalog.Format("MiniGame_Ended_Title", lang, e.MiniGameTypeName),
                    DiscordTextCatalog.Format("MiniGame_Ended_Description", lang, DiscordFormatting.EscapeMarkdown(e.WinnerName)),
                    DiscordColors.Event,
                    e.TimestampUtc,
                    footer)),
            InvasionStartedEvent e => (DiscordChannelCategory.Events, new DiscordEmbedPayload(
                e.InvasionName,
                DiscordTextCatalog.Format(
                    "Invasion_Started_Description",
                    lang,
                    DiscordFormatting.EscapeMarkdown(e.MapName ?? DiscordTextCatalog.Get("Event_Location", lang))),
                DiscordColors.Event,
                e.TimestampUtc,
                footer)),
            InvasionEndedEvent e => (DiscordChannelCategory.Events, new DiscordEmbedPayload(
                e.InvasionName,
                DiscordTextCatalog.Get("Invasion_Ended_Description", lang),
                DiscordColors.Event,
                e.TimestampUtc,
                footer)),
            CastleSiegeStateChangedEvent e => FormatCastleSiege(e, lang, footer),
            MonsterItemDroppedEvent e => (DiscordChannelCategory.WorldNews, new DiscordEmbedPayload(
                DiscordTextCatalog.Get("ItemDropped_Title", lang),
                DiscordTextCatalog.Format(
                    "ItemDropped_Description",
                    lang,
                    DiscordFormatting.EscapeMarkdown(e.KillerName ?? "?"),
                    DiscordFormatting.EscapeMarkdown(e.ItemName),
                    DiscordFormatting.EscapeMarkdown(e.MonsterName),
                    DiscordFormatting.EscapeMarkdown(e.MapName)),
                DiscordColors.SuccessGreen,
                e.TimestampUtc,
                footer)),
            BossKilledEvent e => (DiscordChannelCategory.WorldNews, new DiscordEmbedPayload(
                DiscordTextCatalog.Get("BossKilled_Title", lang),
                DiscordTextCatalog.Format(
                    "BossKilled_Description",
                    lang,
                    DiscordFormatting.EscapeMarkdown(e.KillerName),
                    DiscordFormatting.EscapeMarkdown(e.MonsterName),
                    DiscordFormatting.EscapeMarkdown(e.MapName)),
                DiscordColors.DangerRed,
                e.TimestampUtc,
                footer)),
            CharacterLevelMilestoneEvent e => (DiscordChannelCategory.WorldNews, new DiscordEmbedPayload(
                DiscordTextCatalog.Get("LevelMilestone_Title", lang),
                DiscordTextCatalog.Format(
                    e.IsMasterLevel ? "MasterLevelMilestone_Description" : "LevelMilestone_Description",
                    lang,
                    DiscordFormatting.EscapeMarkdown(e.CharacterName),
                    DiscordFormatting.EscapeMarkdown(e.CharacterClassName),
                    e.Level),
                DiscordColors.MilestoneGold,
                e.TimestampUtc,
                footer)),
            WorldBossAnnouncedEvent e => FormatWorldBoss(e, lang, footer),
            CommunityHighlightEvent e => FormatCommunityHighlight(e, lang, footer),
            GlobalNoticeEvent e => (DiscordChannelCategory.Notices, new DiscordEmbedPayload(
                DiscordTextCatalog.Get("GlobalNotice_Title", lang),
                DiscordFormatting.EscapeMarkdown(e.Message.TrimStart('!').Trim()),
                DiscordColors.NoticePurple,
                e.TimestampUtc,
                footer)),
            _ => null,
        };
    }

    private static (DiscordChannelCategory Category, DiscordEmbedPayload Embed)? FormatCastleSiege(
        CastleSiegeStateChangedEvent e,
        string lang,
        string? footer)
    {
        string? desc = e.StateName switch
        {
            "RegisterGuild" => DiscordTextCatalog.Format("CastleSiegeRegistration_Description", lang, DiscordFormatting.FullTimestamp(e.TimestampUtc)),
            "Ready" => DiscordTextCatalog.Format("CastleSiegeReady_Description", lang, DiscordFormatting.RelativeTimestamp(e.TimestampUtc)),
            "Start" => DiscordTextCatalog.Format("CastleSiegeStarted_Description", lang, DiscordFormatting.RelativeTimestamp(e.TimestampUtc)),
            "End" => string.IsNullOrWhiteSpace(e.DefendingAllianceName)
                ? DiscordTextCatalog.Get("CastleSiegeEndedWithoutOwner_Description", lang)
                : DiscordTextCatalog.Format("CastleSiegeEndedWithOwner_Description", lang, DiscordFormatting.EscapeMarkdown(e.DefendingAllianceName)),
            _ => null,
        };

        return desc is null
            ? null
            : (DiscordChannelCategory.CastleSiege, new DiscordEmbedPayload(
                DiscordTextCatalog.Get("CastleSiege_Title", lang),
                desc,
                DiscordColors.CastleSiegeAndStaff,
                e.TimestampUtc,
                footer));
    }

    private static (DiscordChannelCategory Category, DiscordEmbedPayload Embed) FormatWorldBoss(
        WorldBossAnnouncedEvent e,
        string lang,
        string? footer)
    {
        var location = $"{DiscordFormatting.EscapeMarkdown(e.MapName)} ({e.SpawnX}, {e.SpawnY})";
        var desc = e.Spawned
            ? location
            : e.SpawnAtUtc is { } at
                ? $"{location} ({DiscordFormatting.RelativeTimestamp(at)})"
                : location;
        return (DiscordChannelCategory.Events, new DiscordEmbedPayload(
            DiscordFormatting.EscapeMarkdown(e.BossName),
            desc,
            DiscordColors.Event,
            e.TimestampUtc,
            footer));
    }

    private static (DiscordChannelCategory Category, DiscordEmbedPayload Embed) FormatCommunityHighlight(
        CommunityHighlightEvent e,
        string lang,
        string? footer)
    {
        var body = DiscordTextCatalog.IsVietnamese(lang) ? e.HeadlineVi : e.HeadlineEn;
        if (!string.IsNullOrWhiteSpace(e.Detail))
        {
            body = $"{body}\n{e.Detail}";
        }

        var color = e.Category switch
        {
            "RareDrop" => DiscordColors.SuccessGreen,
            "WorldBossKill" => DiscordColors.DangerRed,
            _ => DiscordColors.MilestoneGold,
        };

        return (DiscordChannelCategory.WorldNews, new DiscordEmbedPayload(
            DiscordTextCatalog.Get("CommunityHighlight_Title", lang),
            body,
            color,
            e.TimestampUtc,
            footer));
    }

    private (DiscordChannelCategory Category, DiscordEmbedPayload Embed)? FormatMiniGameOpened(
        MiniGameEntranceOpenedEvent e,
        string lang,
        string? footer)
    {
        var enterEndsAt = e.TimestampUtc + e.OpenDuration;
        if (!deduplicator.TryMarkAnnounced(e.ServerId, e.MiniGameTypeName, enterEndsAt, e.TimestampUtc))
        {
            return null;
        }

        var embed = new DiscordEmbedPayload(
            DiscordTextCatalog.Format("MiniGame_EntranceOpened_Title", lang, e.MiniGameTypeName),
            DiscordTextCatalog.Format(
                "MiniGame_EntranceOpened_Description",
                lang,
                DiscordFormatting.RelativeTimestamp(enterEndsAt),
                e.MinimumPlayerLevel,
                e.MaximumPlayerLevel),
            DiscordColors.Event,
            e.TimestampUtc,
            footer);
        return (DiscordChannelCategory.Events, embed);
    }
}
