// <copyright file="DiscordCommands.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using System.Threading;
using global::Discord;
using Microsoft.Extensions.Logging;

/// <summary>
/// Data source port queried by public informational slash commands (<c>/online</c>, <c>/who</c>, <c>/guild</c>, <c>/events</c>, <c>/rank</c>).
/// </summary>
public interface IDiscordGameDataSource
{
    /// <summary>Returns snapshots of all game servers sorted ascending by ID.</summary>
    /// <returns>Server snapshots.</returns>
    IReadOnlyList<GameServerSnapshot> GetGameServers();

    /// <summary>Looks up character summary details.</summary>
    /// <param name="name">Character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Character snapshot, or <see langword="null"/> if missing.</returns>
    ValueTask<CharacterSnapshot?> GetCharacterAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Looks up guild summary details.</summary>
    /// <param name="name">Guild name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Guild snapshot, or <see langword="null"/> if missing.</returns>
    ValueTask<GuildSnapshot?> GetGuildAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Lists upcoming events within the next 24 hours.</summary>
    /// <param name="window">Time window from now.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Upcoming event entries.</returns>
    ValueTask<IReadOnlyList<UpcomingEventSnapshot>> GetUpcomingEventsAsync(TimeSpan window, CancellationToken cancellationToken = default);

    /// <summary>Returns top-ranked characters (cached for 2 minutes under a single lock).</summary>
    /// <param name="count">Maximum count (default 10).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ranked characters.</returns>
    ValueTask<IReadOnlyList<CharacterSnapshot>> GetRankingAsync(int count, CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines slash command metadata and executes informational slash commands plus setup report formatting.
/// </summary>
public sealed class DiscordCommands
{
    /// <summary>Default upcoming-events horizon (24 hours).</summary>
    public static readonly TimeSpan UpcomingEventsWindow = TimeSpan.FromHours(24);

    /// <summary>Default number of ranked characters shown by <c>/rank</c>.</summary>
    public const int RankingCount = 10;

    private readonly IDiscordGameDataSource _data;
    private readonly CultureInfo _culture;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordCommands"/> class.
    /// </summary>
    /// <param name="data">Game data source.</param>
    /// <param name="culture">Response culture.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordCommands(
        IDiscordGameDataSource data,
        CultureInfo culture,
        TimeProvider? timeProvider = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        this._data = data;
        this._culture = culture;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger;
    }

    /// <summary>
    /// Returns localized definitions for all 15 top-level slash commands (including nested subcommands, choices, and gates) per spec §2.8.
    /// </summary>
    /// <param name="culture">Target localization culture.</param>
    /// <returns>The ordered slash command definitions.</returns>
    public static IReadOnlyList<DiscordCommandDefinition> GetDefinitions(CultureInfo culture)
    {
        var notifyChoices = new DiscordCommandChoiceDefinition[]
        {
            new(DiscordLocalization.Get("Notify_Type_Login", culture), "login"),
            new(DiscordLocalization.Get("Notify_Type_Letter", culture), "letter"),
            new(DiscordLocalization.Get("Notify_Type_Friend", culture), "friend"),
        };

        var scopeOption = new DiscordCommandOptionDefinition(
            "scope",
            DiscordLocalization.Get("Command_GuildChat_ScopeOption", culture),
            IsRequired: false,
            DiscordCommandOptionKind.String,
            [
                new(DiscordLocalization.Get("Command_GuildChat_ScopeGuild", culture), "guild"),
                new(DiscordLocalization.Get("Command_GuildChat_ScopeAlliance", culture), "alliance"),
            ]);

        return
        [
            new("online", DiscordLocalization.Get("Command_Online_Description", culture), [], IsEphemeral: false, GuildOnly: false),
            new("who", DiscordLocalization.Get("Command_Who_Description", culture), [new("character", DiscordLocalization.Get("Command_Who_CharacterOption", culture), true)], IsEphemeral: false, GuildOnly: false),
            new("guild", DiscordLocalization.Get("Command_Guild_Description", culture), [new("name", DiscordLocalization.Get("Command_Guild_GuildOption", culture), true)], IsEphemeral: false, GuildOnly: false),
            new("events", DiscordLocalization.Get("Command_Events_Description", culture), [], IsEphemeral: false, GuildOnly: false),
            new("rank", DiscordLocalization.Get("Command_Rank_Description", culture), [], IsEphemeral: false, GuildOnly: false),
            new("link", DiscordLocalization.Get("Command_Link_Description", culture), [new("code", DiscordLocalization.Get("Command_Link_CodeOption", culture), true)], IsEphemeral: true, GuildOnly: false),
            new("unlink", DiscordLocalization.Get("Command_Unlink_Description", culture), [], IsEphemeral: true, GuildOnly: false),
            new("character", DiscordLocalization.Get("Command_Character_Description", culture), [new("name", DiscordLocalization.Get("Command_Character_NameOption", culture), true)], IsEphemeral: true, GuildOnly: false),
            new(
                "notify",
                DiscordLocalization.Get("Command_Notify_Description", culture),
                [
                    new("type", DiscordLocalization.Get("Command_Notify_TypeOption", culture), IsRequired: true, DiscordCommandOptionKind.String, notifyChoices),
                    new("enabled", DiscordLocalization.Get("Command_Notify_EnabledOption", culture), IsRequired: true, DiscordCommandOptionKind.Boolean),
                ],
                IsEphemeral: true,
                GuildOnly: false),
            new(
                "say",
                DiscordLocalization.Get("Command_Say_Description", culture),
                [new("message", DiscordLocalization.Get("Command_Say_MessageOption", culture), IsRequired: true)],
                IsEphemeral: true,
                GuildOnly: true),
            new(
                "guildchat",
                DiscordLocalization.Get("Command_GuildChat_Description", culture),
                [],
                IsEphemeral: true,
                GuildOnly: true,
                Subcommands:
                [
                    new("bind", DiscordLocalization.Get("Command_GuildChat_Bind_Description", culture), [scopeOption]),
                    new("create", DiscordLocalization.Get("Command_GuildChat_Create_Description", culture), [scopeOption]),
                    new("unbind", DiscordLocalization.Get("Command_GuildChat_Unbind_Description", culture), [scopeOption]),
                ]),
            new(
                "hnmo",
                DiscordLocalization.Get("Command_Hnmo_Description", culture),
                [],
                IsEphemeral: true,
                GuildOnly: true,
                Subcommands:
                [
                    new("setup", DiscordLocalization.Get("Command_Setup_Description", culture), []),
                ],
                RequiresAdministrator: true),
            new("announce", DiscordLocalization.Get("Command_Announce_Description", culture), [new("text", DiscordLocalization.Get("Command_Announce_TextOption", culture), true)], IsEphemeral: true, GuildOnly: true),
            new("kick", DiscordLocalization.Get("Command_Kick_Description", culture), [new("character", DiscordLocalization.Get("Command_Who_CharacterOption", culture), true)], IsEphemeral: true, GuildOnly: true),
            new("ban", DiscordLocalization.Get("Command_Ban_Description", culture), [new("character", DiscordLocalization.Get("Command_Who_CharacterOption", culture), true)], IsEphemeral: true, GuildOnly: true),
        ];
    }

    /// <summary>
    /// Builds Discord.Net <see cref="SlashCommandProperties"/> payloads for all 15 slash commands (including nested subcommands, choices, contexts, and default permissions).
    /// </summary>
    /// <param name="culture">Target localization culture.</param>
    /// <returns>Built slash command property objects ready for bulk registration.</returns>
    public static IReadOnlyList<SlashCommandProperties> BuildSlashCommandProperties(CultureInfo culture)
    {
        var definitions = GetDefinitions(culture);
        var built = new List<SlashCommandProperties>(definitions.Count);

        foreach (var def in definitions)
        {
            var builder = new SlashCommandBuilder()
                .WithName(def.Name)
                .WithDescription(def.Description)
                .WithContextTypes(def.GuildOnly
                    ? [InteractionContextType.Guild]
                    : [InteractionContextType.Guild, InteractionContextType.BotDm, InteractionContextType.PrivateChannel]);

            if (def.RequiresAdministrator)
            {
                builder.WithDefaultMemberPermissions(GuildPermission.Administrator);
            }

            foreach (var opt in def.Options)
            {
                builder.AddOption(BuildOptionBuilder(opt));
            }

            if (def.Subcommands is { Count: > 0 })
            {
                foreach (var sub in def.Subcommands)
                {
                    var subBuilder = new SlashCommandOptionBuilder()
                        .WithName(sub.Name)
                        .WithDescription(sub.Description)
                        .WithType(ApplicationCommandOptionType.SubCommand);

                    foreach (var subOpt in sub.Options)
                    {
                        subBuilder.AddOption(BuildOptionBuilder(subOpt));
                    }

                    builder.AddOption(subBuilder);
                }
            }

            built.Add(builder.Build());
        }

        return built;
    }

    /// <summary>
    /// Executes the <c>/hnmo</c> slash command group (<c>/hnmo setup</c>), enforcing both guild context and runtime <c>Administrator</c> permission.
    /// </summary>
    /// <param name="subcommandName">Invoked subcommand name.</param>
    /// <param name="isGuildContext">Whether invoked inside a Discord guild.</param>
    /// <param name="callerIsAdministrator">Whether caller holds <c>GuildPermissions.Administrator</c>.</param>
    /// <param name="runProvisioningAsync">Callback performing idempotent guild provisioning.</param>
    /// <param name="culture">Response culture.</param>
    /// <param name="timestampUtc">Embed timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The reply embed.</returns>
    public static async ValueTask<DiscordEmbed> ExecuteHnmoSlashAsync(
        string? subcommandName,
        bool isGuildContext,
        bool callerIsAdministrator,
        Func<CancellationToken, ValueTask<DiscordProvisioningResult>> runProvisioningAsync,
        CultureInfo culture,
        DateTime timestampUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runProvisioningAsync);
        if (!string.Equals(subcommandName, "setup", StringComparison.Ordinal))
        {
            return new DiscordEmbed("hnmo", DiscordLocalization.Get("Command_Failed", culture), DiscordMarkdown.EventColor, timestampUtc);
        }

        if (!isGuildContext || !callerIsAdministrator)
        {
            return FormatSetupAdminRequired(culture, timestampUtc);
        }

        var result = await runProvisioningAsync(cancellationToken).ConfigureAwait(false);
        return FormatSetupReport(result, culture, timestampUtc);
    }

    /// <summary>Formats the result of <c>/hnmo setup</c>.</summary>
    /// <param name="result">Provisioning outcome.</param>
    /// <param name="culture">Target culture.</param>
    /// <param name="timestampUtc">Embed timestamp.</param>
    /// <returns>Formatted setup summary embed.</returns>
    public static DiscordEmbed FormatSetupReport(DiscordProvisioningResult result, CultureInfo culture, DateTime timestampUtc)
    {
        ArgumentNullException.ThrowIfNull(result);
        var lines = new List<string>();

        if (result.Created.Count > 0)
        {
            lines.Add(DiscordLocalization.Format("Setup_Created", culture, string.Join(", ", result.Created.Select(DiscordMarkdown.Escape))));
        }

        if (result.Adopted.Count > 0)
        {
            lines.Add(DiscordLocalization.Format("Setup_Adopted", culture, string.Join(", ", result.Adopted.Select(DiscordMarkdown.Escape))));
        }

        if (result.PublicCategories.Count > 0)
        {
            lines.Add(DiscordLocalization.Format("Setup_PublicCategories", culture, string.Join(", ", result.PublicCategories.Select(DiscordMarkdown.Escape))));
        }

        if (result.Failed.Count > 0)
        {
            lines.Add(DiscordLocalization.Format("Setup_Failed", culture, string.Join(", ", result.Failed.Select(f => $"{DiscordMarkdown.Escape(f.Name)} ({f.Reason})"))));
            lines.Add(DiscordLocalization.Get("Setup_FailedHint", culture));
        }

        return new DiscordEmbed(
            DiscordLocalization.Get("Setup_Title", culture),
            string.Join('\n', lines),
            DiscordMarkdown.EventColor,
            timestampUtc);
    }

    /// <summary>Builds the error embed returned when a non-administrator invokes <c>/hnmo setup</c>.</summary>
    /// <param name="culture">Target culture.</param>
    /// <param name="timestampUtc">Embed timestamp.</param>
    /// <returns>The refusal embed.</returns>
    public static DiscordEmbed FormatSetupAdminRequired(CultureInfo culture, DateTime timestampUtc) =>
        new(
            DiscordLocalization.Get("Setup_Title", culture),
            DiscordLocalization.Get("Setup_AdministratorRequired", culture),
            DiscordMarkdown.EventColor,
            timestampUtc);

    /// <summary>Executes an informational slash command by name.</summary>
    /// <param name="commandName">Command name (<c>online</c>, <c>who</c>, <c>guild</c>, <c>events</c>, <c>rank</c>).</param>
    /// <param name="argument">Optional argument string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The reply embed.</returns>
    public async ValueTask<DiscordEmbed> ExecuteAsync(string commandName, string? argument = null, CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            return commandName switch
            {
                "online" => this.FormatOnline(now),
                "who" => await this.ExecuteWhoAsync(argument ?? string.Empty, now, cancellationToken).ConfigureAwait(false),
                "guild" => await this.ExecuteGuildAsync(argument ?? string.Empty, now, cancellationToken).ConfigureAwait(false),
                "events" => await this.ExecuteEventsAsync(now, cancellationToken).ConfigureAwait(false),
                "rank" => await this.ExecuteRankAsync(now, cancellationToken).ConfigureAwait(false),
                _ => new DiscordEmbed(commandName, DiscordLocalization.Get("Command_Failed", this._culture), DiscordMarkdown.EventColor, now),
            };
        }
        catch (Exception ex)
        {
            this._logger?.LogWarning("Discord command '/{Command}' failed: {Message}", commandName, DiscordSecretRedactor.Redact(ex));
            return new DiscordEmbed(commandName, DiscordLocalization.Get("Command_Failed", this._culture), DiscordMarkdown.EventColor, now);
        }
    }

    private DiscordEmbed FormatOnline(DateTime now)
    {
        var servers = this._data.GetGameServers();
        var lines = new List<string>(servers.Count + 1);
        var total = 0;

        foreach (var server in servers.OrderBy(static s => s.Id))
        {
            var name = DiscordMarkdown.Escape(server.Name);
            if (server.IsOnline)
            {
                total += server.PlayerCount;
                lines.Add(DiscordLocalization.Format("Online_ServerLine", this._culture, name, server.PlayerCount, server.MaximumConnections));
            }
            else
            {
                lines.Add(DiscordLocalization.Format("Online_ServerOffline", this._culture, name));
            }
        }

        lines.Add(DiscordLocalization.Format("Online_Total", this._culture, total));
        return new DiscordEmbed(
            DiscordLocalization.Get("Online_Title", this._culture),
            string.Join('\n', lines),
            DiscordMarkdown.EventColor,
            now);
    }

    private async ValueTask<DiscordEmbed> ExecuteWhoAsync(string name, DateTime now, CancellationToken cancellationToken)
    {
        var character = await this._data.GetCharacterAsync(name, cancellationToken).ConfigureAwait(false);
        if (character is null)
        {
            return new DiscordEmbed(
                name,
                DiscordLocalization.Format("Character_NotFound", this._culture, DiscordMarkdown.Escape(name)),
                DiscordMarkdown.EventColor,
                now);
        }

        var levelLine = this.FormatLevels(character);
        var statusLine = character.OnlineServerName is null
            ? DiscordLocalization.Get("Character_Offline", this._culture)
            : DiscordLocalization.Format("Character_OnlineOn", this._culture, DiscordMarkdown.Escape(character.OnlineServerName));

        return new DiscordEmbed(
            character.Name,
            $"{character.CharacterClassName}\n{levelLine}\n{statusLine}",
            DiscordMarkdown.EventColor,
            now);
    }

    private async ValueTask<DiscordEmbed> ExecuteGuildAsync(string name, DateTime now, CancellationToken cancellationToken)
    {
        var guild = await this._data.GetGuildAsync(name, cancellationToken).ConfigureAwait(false);
        if (guild is null)
        {
            return new DiscordEmbed(
                name,
                DiscordLocalization.Format("Guild_NotFound", this._culture, DiscordMarkdown.Escape(name)),
                DiscordMarkdown.EventColor,
                now);
        }

        var lines = new List<string>(3);
        if (!string.IsNullOrEmpty(guild.MasterName))
        {
            lines.Add(DiscordLocalization.Format("Guild_Master", this._culture, DiscordMarkdown.Escape(guild.MasterName)));
        }

        lines.Add(DiscordLocalization.Format("Guild_Members", this._culture, guild.MemberCount));
        var onlineText = guild.OnlineMembers.Count > 0
            ? string.Join(", ", guild.OnlineMembers.Select(DiscordMarkdown.Escape))
            : "-";
        lines.Add(DiscordLocalization.Format("Guild_OnlineMembers", this._culture, onlineText));

        return new DiscordEmbed(guild.Name, string.Join('\n', lines), DiscordMarkdown.EventColor, now);
    }

    private async ValueTask<DiscordEmbed> ExecuteEventsAsync(DateTime now, CancellationToken cancellationToken)
    {
        var events = await this._data.GetUpcomingEventsAsync(UpcomingEventsWindow, cancellationToken).ConfigureAwait(false);
        var description = events.Count == 0
            ? DiscordLocalization.Get("Events_None", this._culture)
            : string.Join('\n', events.Select(e => $"{DiscordMarkdown.RelativeTimestamp(e.StartsAtUtc)} {e.Name}"));
        return new DiscordEmbed(
            DiscordLocalization.Get("Events_Title", this._culture),
            description,
            DiscordMarkdown.EventColor,
            now);
    }

    private async ValueTask<DiscordEmbed> ExecuteRankAsync(DateTime now, CancellationToken cancellationToken)
    {
        var ranking = await this._data.GetRankingAsync(RankingCount, cancellationToken).ConfigureAwait(false);
        if (ranking.Count == 0)
        {
            return new DiscordEmbed(
                DiscordLocalization.Get("Rank_Title", this._culture),
                DiscordLocalization.Get("Rank_Empty", this._culture),
                DiscordMarkdown.EventColor,
                now);
        }

        var lines = new List<string>(ranking.Count);
        for (var i = 0; i < ranking.Count; i++)
        {
            var entry = ranking[i];
            lines.Add($"{i + 1}. **{DiscordMarkdown.Escape(entry.Name)}** ({entry.CharacterClassName}) – {this.FormatLevels(entry)}");
        }

        return new DiscordEmbed(
            DiscordLocalization.Get("Rank_Title", this._culture),
            string.Join('\n', lines),
            DiscordMarkdown.EventColor,
            now);
    }

    private string FormatLevels(CharacterSnapshot character)
    {
        var parts = new List<string>(3)
        {
            DiscordLocalization.Format("Character_Level", this._culture, character.Level),
        };

        if (character.MasterLevel > 0)
        {
            parts.Add(DiscordLocalization.Format("Character_MasterLevel", this._culture, character.MasterLevel));
        }

        if (character.Resets > 0)
        {
            parts.Add(DiscordLocalization.Format("Character_Resets", this._culture, character.Resets));
        }

        return string.Join(", ", parts);
    }

    private static SlashCommandOptionBuilder BuildOptionBuilder(DiscordCommandOptionDefinition opt)
    {
        var optionBuilder = new SlashCommandOptionBuilder()
            .WithName(opt.Name)
            .WithDescription(opt.Description)
            .WithRequired(opt.IsRequired)
            .WithType(opt.Kind == DiscordCommandOptionKind.Boolean
                ? ApplicationCommandOptionType.Boolean
                : ApplicationCommandOptionType.String);

        if (opt.Choices is { Count: > 0 })
        {
            foreach (var choice in opt.Choices)
            {
                optionBuilder.AddChoice(choice.Name, choice.Value);
            }
        }

        return optionBuilder;
    }
}
