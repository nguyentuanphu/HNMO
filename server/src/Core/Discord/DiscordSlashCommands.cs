// <copyright file="DiscordSlashCommands.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Threading;
using DiscordNet = global::Discord;

/// <summary>Slash command definitions, status/ranking helpers, and dual-gate GM checks (§2.8, §5.10, §5.11).</summary>
public sealed class DiscordSlashCommands
{
    /// <summary>Maximum GM announcement length (§5.10).</summary>
    public const int MaxAnnouncementLength = 200;

    private static readonly TimeSpan RankCacheTtl = TimeSpan.FromMinutes(2);
    private readonly SemaphoreSlim _rankLock = new(1, 1);
    private readonly Dictionary<int, (DateTime FetchedAtUtc, IReadOnlyList<(string Name, int Level, int Resets)> Entries)> _rankCache = new();

    /// <summary>Builds all 15 top-level Discord slash command properties (§2.8).</summary>
    /// <returns>The application command properties.</returns>
    public static IReadOnlyList<DiscordNet.ApplicationCommandProperties> BuildDefinitions()
    {
        var globalContexts = new[]
        {
            DiscordNet.InteractionContextType.Guild,
            DiscordNet.InteractionContextType.BotDm,
            DiscordNet.InteractionContextType.PrivateChannel,
        };
        var guildOnly = new[] { DiscordNet.InteractionContextType.Guild };

        return
        [
            new DiscordNet.SlashCommandBuilder().WithName("online").WithDescription("Show online servers and player counts.").WithContextTypes(globalContexts).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("who").WithDescription("Look up a character.").WithContextTypes(globalContexts)
                .AddOption("character", DiscordNet.ApplicationCommandOptionType.String, "Character name.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("guild").WithDescription("Show guild details.").WithContextTypes(globalContexts)
                .AddOption("name", DiscordNet.ApplicationCommandOptionType.String, "Guild name.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("events").WithDescription("Show upcoming events in the next 24 hours.").WithContextTypes(globalContexts).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("rank").WithDescription("Show top ranked characters.").WithContextTypes(globalContexts).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("link").WithDescription("Link your Discord user using an in-game code.").WithContextTypes(globalContexts)
                .AddOption("code", DiscordNet.ApplicationCommandOptionType.String, "Link code from /discord link.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("unlink").WithDescription("Unlink your Discord user.").WithContextTypes(globalContexts).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("character").WithDescription("Select your active character.").WithContextTypes(globalContexts)
                .AddOption("name", DiscordNet.ApplicationCommandOptionType.String, "Character name.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("notify").WithDescription("Configure direct message notifications.").WithContextTypes(globalContexts)
                .AddOption(new DiscordNet.SlashCommandOptionBuilder()
                    .WithName("type")
                    .WithDescription("Notification type.")
                    .WithType(DiscordNet.ApplicationCommandOptionType.String)
                    .WithRequired(true)
                    .AddChoice("login", "login")
                    .AddChoice("letter", "letter")
                    .AddChoice("friend", "friend"))
                .AddOption("enabled", DiscordNet.ApplicationCommandOptionType.Boolean, "Whether to enable it.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("say").WithDescription("Send a message to the bound game chat.").WithContextTypes(guildOnly)
                .AddOption("message", DiscordNet.ApplicationCommandOptionType.String, "Message text.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("guildchat").WithDescription("Manage guild or alliance chat bridge.").WithContextTypes(guildOnly)
                .AddOption(new DiscordNet.SlashCommandOptionBuilder().WithName("bind").WithDescription("Bind this channel.").WithType(DiscordNet.ApplicationCommandOptionType.SubCommand)
                    .AddOption(new DiscordNet.SlashCommandOptionBuilder().WithName("scope").WithDescription("Scope.").WithType(DiscordNet.ApplicationCommandOptionType.String).AddChoice("guild", "guild").AddChoice("alliance", "alliance")))
                .AddOption(new DiscordNet.SlashCommandOptionBuilder().WithName("create").WithDescription("Create a hosted channel.").WithType(DiscordNet.ApplicationCommandOptionType.SubCommand)
                    .AddOption(new DiscordNet.SlashCommandOptionBuilder().WithName("scope").WithDescription("Scope.").WithType(DiscordNet.ApplicationCommandOptionType.String).AddChoice("guild", "guild").AddChoice("alliance", "alliance")))
                .AddOption(new DiscordNet.SlashCommandOptionBuilder().WithName("unbind").WithDescription("Unbind this channel.").WithType(DiscordNet.ApplicationCommandOptionType.SubCommand)
                    .AddOption(new DiscordNet.SlashCommandOptionBuilder().WithName("scope").WithDescription("Scope.").WithType(DiscordNet.ApplicationCommandOptionType.String).AddChoice("guild", "guild").AddChoice("alliance", "alliance"))).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("hnmo").WithDescription("HNMO server setup.").WithContextTypes(guildOnly)
                .WithDefaultMemberPermissions(DiscordNet.GuildPermission.Administrator)
                .AddOption("setup", DiscordNet.ApplicationCommandOptionType.SubCommand, "Provision roles and channels.").Build(),
            new DiscordNet.SlashCommandBuilder().WithName("announce").WithDescription("Broadcast an announcement to all game servers.").WithContextTypes(guildOnly)
                .AddOption("text", DiscordNet.ApplicationCommandOptionType.String, "Announcement text.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("kick").WithDescription("Disconnect an online character.").WithContextTypes(guildOnly)
                .AddOption("character", DiscordNet.ApplicationCommandOptionType.String, "Character name.", isRequired: true).Build(),
            new DiscordNet.SlashCommandBuilder().WithName("ban").WithDescription("Ban an account by character name.").WithContextTypes(guildOnly)
                .AddOption("character", DiscordNet.ApplicationCommandOptionType.String, "Character name.", isRequired: true).Build(),
        ];
    }

    /// <summary>Evaluates dual-gate GM authorization (§5.10).</summary>
    /// <param name="isOnRoutingGuild">Whether the command ran on the routing guild.</param>
    /// <param name="hasGmDiscordRole">Whether the caller holds the <c>GM</c> role on the routing guild.</param>
    /// <param name="ownsGameMasterCharacter">Whether the linked account owns its selected <c>GameMaster</c> character.</param>
    /// <returns><c>true</c> if authorized.</returns>
    public static bool IsAuthorizedGameMaster(bool isOnRoutingGuild, bool hasGmDiscordRole, bool ownsGameMasterCharacter)
        => isOnRoutingGuild && hasGmDiscordRole && ownsGameMasterCharacter;

    /// <summary>Validates and trims a <c>/announce</c> message (§5.10).</summary>
    /// <param name="rawText">The raw argument.</param>
    /// <param name="trimmed">The trimmed text when valid.</param>
    /// <returns><c>true</c> when non-empty and &lt;= 200 chars.</returns>
    public static bool TryValidateAnnouncement(string? rawText, out string trimmed)
    {
        trimmed = rawText?.Trim() ?? string.Empty;
        return trimmed.Length > 0 && trimmed.Length <= MaxAnnouncementLength;
    }

    /// <summary>Builds the status embed color (<c>0x2ECC71</c> if any server online, else <c>0xE74C3C</c>) (§5.11).</summary>
    /// <param name="anyServerOnline">Whether at least one game server is online.</param>
    /// <returns>The 24-bit RGB color.</returns>
    public static int GetStatusColor(bool anyServerOnline)
        => anyServerOnline ? DiscordColors.SuccessGreen : DiscordColors.DangerRed;

    /// <summary>Returns cached top-<paramref name="count"/> ranking entries for 2 minutes under an async lock (§5.11).</summary>
    /// <param name="count">The requested count (typically 10).</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <param name="loader">The DB query callback.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The ranking entries.</returns>
    public async Task<IReadOnlyList<(string Name, int Level, int Resets)>> GetRankingAsync(
        int count,
        DateTime utcNow,
        Func<int, CancellationToken, Task<IReadOnlyList<(string Name, int Level, int Resets)>>> loader,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(loader);
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        await this._rankLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._rankCache.TryGetValue(count, out var cached) && now - cached.FetchedAtUtc < RankCacheTtl)
            {
                return cached.Entries;
            }

            var fresh = await loader(count, cancellationToken).ConfigureAwait(false);
            this._rankCache[count] = (now, fresh);
            return fresh;
        }
        finally
        {
            this._rankLock.Release();
        }
    }
}
