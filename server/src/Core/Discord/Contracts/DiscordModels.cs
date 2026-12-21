// <copyright file="DiscordModels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using HNMO.DataModel.Entities;

/// <summary>
/// Outcome of sending an admin panel test notification to a category.
/// </summary>
/// <param name="Outcome">The classified delivery outcome.</param>
/// <param name="Detail">Optional redacted diagnostic detail.</param>
public sealed record DiscordTestResult(DiscordTestOutcome Outcome, string? Detail = null);

/// <summary>
/// Option item representing a Discord server or text channel in the admin UI.
/// </summary>
/// <param name="Id">The Discord snowflake ID.</param>
/// <param name="Name">The display name.</param>
public sealed record DiscordChannelOption(ulong Id, string Name);

/// <summary>
/// Diagnostic summary of a Discord server checked against bot permissions and layout roles.
/// </summary>
/// <param name="MissingPermissions">Names of required permissions missing from the bot.</param>
/// <param name="Roles">Role assignability state keyed by role key.</param>
public sealed record DiscordServerCheck(
    IReadOnlyList<string> MissingPermissions,
    IReadOnlyDictionary<string, DiscordRoleState> Roles);

/// <summary>
/// Summary of a persisted guild or alliance chat binding displayed in the admin panel.
/// </summary>
/// <param name="Id">The binding identifier.</param>
/// <param name="GuildId">The persistent guild identifier (alliance master guild ID for alliances).</param>
/// <param name="GuildName">The resolved guild name, if available.</param>
/// <param name="Scope">Whether the binding mirrors guild or alliance chat.</param>
/// <param name="ExternalServerId">The Discord server snowflake ID.</param>
/// <param name="ExternalChannelId">The Discord channel snowflake ID.</param>
/// <param name="IsHosted">Whether the channel is hosted on the game's routing Discord server.</param>
/// <param name="BoundBy">The character name that created the binding.</param>
/// <param name="BoundAt">The UTC timestamp when the binding was created.</param>
public sealed record DiscordChatBindingInfo(
    Guid Id,
    Guid GuildId,
    string? GuildName,
    GuildChatScope Scope,
    ulong ExternalServerId,
    ulong ExternalChannelId,
    bool IsHosted,
    string? BoundBy,
    DateTime BoundAt);

/// <summary>
/// Result of provisioning missing roles, categories, and channels on a Discord server.
/// </summary>
public sealed class DiscordProvisioningResult
{
    /// <summary>Gets items newly created on Discord.</summary>
    public List<string> Created { get; } = [];

    /// <summary>Gets existing items adopted without modification.</summary>
    public List<string> Adopted { get; } = [];

    /// <summary>Gets private categories created publicly because roles failed (empty under fail-closed provisioning).</summary>
    public List<string> PublicCategories { get; } = [];

    /// <summary>Gets items that failed provisioning with reason text.</summary>
    public List<(string Name, string Reason)> Failed { get; } = [];
}

/// <summary>
/// Basic snapshot of a game server used for status embeds and `/online`.
/// </summary>
/// <param name="Id">The server identifier.</param>
/// <param name="Name">The server description/name.</param>
/// <param name="IsOnline">Whether the server is currently started.</param>
/// <param name="PlayerCount">The reported player count (respecting load-indicator overrides).</param>
/// <param name="MaximumConnections">The maximum player capacity.</param>
public sealed record GameServerSnapshot(byte Id, string Name, bool IsOnline, int PlayerCount, int MaximumConnections);

/// <summary>
/// Character details returned by the game data provider for `/who` and `/rank`.
/// </summary>
/// <param name="Name">The character name.</param>
/// <param name="CharacterClassName">The translated class name.</param>
/// <param name="Level">The regular level.</param>
/// <param name="MasterLevel">The master level.</param>
/// <param name="Resets">The reset count.</param>
/// <param name="OnlineServerName">The online server name, or <see langword="null"/> when offline.</param>
public sealed record CharacterSnapshot(
    string Name,
    string CharacterClassName,
    int Level,
    int MasterLevel,
    int Resets,
    string? OnlineServerName);

/// <summary>
/// Guild details returned by the game data provider for `/guild`.
/// </summary>
/// <param name="Name">The guild name.</param>
/// <param name="MasterName">The guild master character name, if known.</param>
/// <param name="MemberCount">Total guild member count.</param>
/// <param name="OnlineMembers">Names of currently online guild members.</param>
public sealed record GuildSnapshot(
    string Name,
    string? MasterName,
    int MemberCount,
    IReadOnlyList<string> OnlineMembers);

/// <summary>
/// Upcoming event item returned by the game data provider for `/events`.
/// </summary>
/// <param name="Name">The localized event name.</param>
/// <param name="StartsAtUtc">The UTC start timestamp.</param>
public sealed record UpcomingEventSnapshot(string Name, DateTime StartsAtUtc);

/// <summary>
/// Embed payload sent via webhook or bot REST API.
/// </summary>
/// <param name="Title">Embed title (limit 256 UTF-16 chars).</param>
/// <param name="Description">Embed description (limit 4096 UTF-16 chars).</param>
/// <param name="Color">24-bit RGB embed color integer.</param>
/// <param name="TimestampUtc">UTC timestamp.</param>
/// <param name="Footer">Optional footer text (limit 2048 UTF-16 chars).</param>
public sealed record DiscordEmbed(
    string Title,
    string Description,
    int Color,
    DateTime TimestampUtc,
    string? Footer = null)
{
    /// <summary>Maximum title length allowed by Discord.</summary>
    public const int MaxTitleLength = 256;

    /// <summary>Maximum description length allowed by Discord.</summary>
    public const int MaxDescriptionLength = 4096;

    /// <summary>Maximum footer length allowed by Discord.</summary>
    public const int MaxFooterLength = 2048;

    /// <summary>Maximum combined text length across embeds in a single message.</summary>
    public const int MaxTotalTextLength = 6000;

    /// <summary>Maximum embeds per Discord message.</summary>
    public const int MaxEmbedsPerMessage = 10;

    /// <summary>Gets the combined UTF-16 length of title, description, and optional footer.</summary>
    public int TextLength => this.Title.Length + this.Description.Length + (this.Footer?.Length ?? 0);

    /// <summary>
    /// Returns a copy with title, description, and footer truncated using U+2026 ellipsis when over Discord limits.
    /// </summary>
    /// <returns>The bounded embed.</returns>
    public DiscordEmbed Limit()
    {
        var title = TruncateWithEllipsis(this.Title, MaxTitleLength);
        var description = TruncateWithEllipsis(this.Description, MaxDescriptionLength);
        var footer = this.Footer is null ? null : TruncateWithEllipsis(this.Footer, MaxFooterLength);
        return this with
        {
            Title = title,
            Description = description,
            Footer = footer,
        };
    }

    private static string TruncateWithEllipsis(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        return string.Concat(value.AsSpan(0, maxLength - 1), "…");
    }
}

/// <summary>
/// Represents a single Discord role addition or removal resulting from an account link command.
/// </summary>
/// <param name="UserId">The Discord user snowflake ID.</param>
/// <param name="IsLinked">Whether the linked role should be granted (<see langword="true"/>) or revoked (<see langword="false"/>).</param>
public sealed record DiscordRoleChange(ulong UserId, bool IsLinked);

/// <summary>
/// Represents a structured answer returned by a Discord slash command handler.
/// </summary>
/// <param name="Embed">The reply embed.</param>
/// <param name="RoleChanges">Optional role updates to execute after replying.</param>
public sealed record DiscordCommandAnswer(
    DiscordEmbed Embed,
    IReadOnlyList<DiscordRoleChange>? RoleChanges = null);

/// <summary>
/// Represents a structured answer returned by a GM slash command handler.
/// </summary>
/// <param name="Reply">The ephemeral reply embed sent to the GM.</param>
/// <param name="StaffAlert">Optional audit embed sent to the staff alerts channel.</param>
/// <param name="Announcement">Optional notice embed sent to the notices channel.</param>
public sealed record DiscordGameMasterAnswer(
    DiscordEmbed Reply,
    DiscordEmbed? StaffAlert = null,
    DiscordEmbed? Announcement = null);

/// <summary>
/// Represents a pending direct message addressed to a linked Discord user.
/// </summary>
/// <param name="UserId">The target Discord user snowflake ID.</param>
/// <param name="Embed">The DM embed.</param>
public sealed record DiscordDirectMessage(ulong UserId, DiscordEmbed Embed);

/// <summary>
/// Value type kind for a Discord slash command option.
/// </summary>
public enum DiscordCommandOptionKind
{
    /// <summary>Text string option.</summary>
    String = 0,

    /// <summary>Boolean toggle option.</summary>
    Boolean = 1,
}

/// <summary>
/// Predefined choice item attached to a string slash command option.
/// </summary>
/// <param name="Name">Localized display label shown in Discord.</param>
/// <param name="Value">Canonical wire string value.</param>
public sealed record DiscordCommandChoiceDefinition(string Name, string Value);

/// <summary>
/// Represents a slash command option definition for localization and registration.
/// </summary>
/// <param name="Name">Option name.</param>
/// <param name="Description">Localized option description.</param>
/// <param name="IsRequired">Whether the option is required.</param>
/// <param name="Kind">Option data type (<see cref="DiscordCommandOptionKind.String"/> or <see cref="DiscordCommandOptionKind.Boolean"/>).</param>
/// <param name="Choices">Optional fixed string choices.</param>
public sealed record DiscordCommandOptionDefinition(
    string Name,
    string Description,
    bool IsRequired,
    DiscordCommandOptionKind Kind = DiscordCommandOptionKind.String,
    IReadOnlyList<DiscordCommandChoiceDefinition>? Choices = null);

/// <summary>
/// Represents a nested slash subcommand definition (e.g. under <c>/guildchat</c> or <c>/hnmo</c>).
/// </summary>
/// <param name="Name">Subcommand name.</param>
/// <param name="Description">Localized subcommand description.</param>
/// <param name="Options">Subcommand options.</param>
public sealed record DiscordSubcommandDefinition(
    string Name,
    string Description,
    IReadOnlyList<DiscordCommandOptionDefinition> Options);

/// <summary>
/// Represents a top-level slash command definition for localization and registration.
/// </summary>
/// <param name="Name">Command name.</param>
/// <param name="Description">Localized command description.</param>
/// <param name="Options">Top-level command options (empty when <paramref name="Subcommands"/> is populated).</param>
/// <param name="IsEphemeral">Whether responses are ephemeral.</param>
/// <param name="GuildOnly">Whether the command is restricted to guild contexts.</param>
/// <param name="Subcommands">Optional nested subcommands.</param>
/// <param name="RequiresAdministrator">Whether default member permissions require <c>Administrator</c>.</param>
public sealed record DiscordCommandDefinition(
    string Name,
    string Description,
    IReadOnlyList<DiscordCommandOptionDefinition> Options,
    bool IsEphemeral,
    bool GuildOnly,
    IReadOnlyList<DiscordSubcommandDefinition>? Subcommands = null,
    bool RequiresAdministrator = false);
