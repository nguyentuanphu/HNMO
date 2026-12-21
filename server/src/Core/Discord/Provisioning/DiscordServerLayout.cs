// <copyright file="DiscordServerLayout.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Declarative schema defining Discord roles, categories, channels, and notification mappings.
/// </summary>
public sealed class DiscordServerLayout
{
    /// <summary>Logical name of the embedded default layout resource.</summary>
    public const string DefaultResourceName = "HNMO.Discord.Provisioning.DefaultLayout.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Gets or sets the roles provisioned on the Discord server.</summary>
    public List<DiscordRoleLayout> Roles { get; set; } = [];

    /// <summary>Gets or sets the categories and channels provisioned on the Discord server.</summary>
    public List<DiscordCategoryLayout> Categories { get; set; } = [];

    /// <summary>
    /// Loads and validates the embedded default layout (<c>HNMO.Discord.Provisioning.DefaultLayout.json</c>).
    /// </summary>
    /// <returns>The validated default layout.</returns>
    public static DiscordServerLayout LoadDefault()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(DefaultResourceName)
            ?? throw new InvalidOperationException($"Embedded layout resource '{DefaultResourceName}' was not found.");
        return Parse(stream);
    }

    /// <summary>
    /// Loads and validates a layout file from disk (supporting realm-specific override lookup for secondary realms).
    /// </summary>
    /// <param name="path">Configured file path.</param>
    /// <param name="realmProfile">Optional realm profile for secondary realm override lookup.</param>
    /// <returns>The validated layout.</returns>
    public static DiscordServerLayout LoadFromFile(string path, DiscordRealmProfile? realmProfile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var resolvedPath = realmProfile?.ResolveLayoutPath(path) ?? path;
        using var stream = File.OpenRead(resolvedPath);
        return Parse(stream);
    }

    /// <summary>
    /// Parses and validates a layout JSON stream.
    /// </summary>
    /// <param name="stream">UTF-8 JSON stream.</param>
    /// <returns>The validated layout.</returns>
    public static DiscordServerLayout Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var layout = JsonSerializer.Deserialize<DiscordServerLayout>(stream, SerializerOptions)
            ?? throw new InvalidOperationException("The Discord server layout is invalid: The document is empty.");
        layout.Validate();
        return layout;
    }

    /// <summary>
    /// Parses and validates a layout JSON string.
    /// </summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The validated layout.</returns>
    public static DiscordServerLayout Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var layout = JsonSerializer.Deserialize<DiscordServerLayout>(json, SerializerOptions)
            ?? throw new InvalidOperationException("The Discord server layout is invalid: The document is empty.");
        layout.Validate();
        return layout;
    }

    /// <summary>
    /// Returns the configured role name for <paramref name="roleKey"/> (case-insensitive), or <see langword="null"/>.
    /// </summary>
    /// <param name="roleKey">Layout role key such as <c>gm</c> or <c>linked</c>.</param>
    /// <returns>The role display name, or <see langword="null"/>.</returns>
    public string? GetRoleName(string roleKey) =>
        this.Roles.FirstOrDefault(r => string.Equals(r.Key, roleKey, StringComparison.OrdinalIgnoreCase))?.Name;

    /// <summary>
    /// Validates uniqueness and referential integrity of all roles, categories, and channels.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when validation fails.</exception>
    public void Validate()
    {
        var roleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var role in this.Roles)
        {
            if (string.IsNullOrWhiteSpace(role.Key) || string.IsNullOrWhiteSpace(role.Name))
            {
                throw new InvalidOperationException("The Discord server layout is invalid: Every role needs a key and a name.");
            }

            if (!roleKeys.Add(role.Key))
            {
                throw new InvalidOperationException($"The Discord server layout is invalid: The role key '{role.Key}' isn't unique.");
            }

            if (!roleNames.Add(role.Name))
            {
                throw new InvalidOperationException($"The Discord server layout is invalid: The role name '{role.Name}' of '{role.Key}' isn't unique.");
            }
        }

        var categoryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var categoryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var channelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var channelNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var category in this.Categories)
        {
            if (string.IsNullOrWhiteSpace(category.Key) || string.IsNullOrWhiteSpace(category.Name))
            {
                throw new InvalidOperationException("The Discord server layout is invalid: Every category needs a key and a name.");
            }

            if (!categoryKeys.Add(category.Key))
            {
                throw new InvalidOperationException($"The Discord server layout is invalid: The category key '{category.Key}' isn't unique.");
            }

            if (!categoryNames.Add(category.Name))
            {
                throw new InvalidOperationException($"The Discord server layout is invalid: The category name '{category.Name}' of '{category.Key}' isn't unique.");
            }

            if (category.VisibleTo is not null)
            {
                foreach (var roleKey in category.VisibleTo)
                {
                    if (!roleKeys.Contains(roleKey))
                    {
                        throw new InvalidOperationException($"The Discord server layout is invalid: The category '{category.Key}' refers to the unknown role '{roleKey}'.");
                    }
                }
            }

            foreach (var channel in category.Channels)
            {
                if (string.IsNullOrWhiteSpace(channel.Key) || string.IsNullOrWhiteSpace(channel.Name))
                {
                    throw new InvalidOperationException("The Discord server layout is invalid: Every channel needs a key and a name.");
                }

                if (!channelKeys.Add(channel.Key))
                {
                    throw new InvalidOperationException($"The Discord server layout is invalid: The channel key '{channel.Key}' isn't unique.");
                }

                if (!channelNames.Add(channel.Name))
                {
                    throw new InvalidOperationException($"The Discord server layout is invalid: The channel name '{channel.Name}' of '{channel.Key}' isn't unique.");
                }
            }
        }
    }
}

/// <summary>Declarative Discord role entry.</summary>
public sealed class DiscordRoleLayout
{
    /// <summary>Gets or sets the logical role key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord role display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional hex color (e.g. <c>#E67E22</c>).</summary>
    public string? Color { get; set; }

    /// <summary>Gets or sets a value indicating whether the role is hoisted in the member list.</summary>
    public bool IsHoisted { get; set; }
}

/// <summary>Declarative Discord category entry.</summary>
public sealed class DiscordCategoryLayout
{
    /// <summary>Gets or sets the logical category key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord category name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets role keys permitted to view this private category.</summary>
    public List<string>? VisibleTo { get; set; }

    /// <summary>Gets or sets channels belonging to this category.</summary>
    public List<DiscordChannelLayout> Channels { get; set; } = [];
}

/// <summary>Declarative Discord text/announcement channel entry.</summary>
public sealed class DiscordChannelLayout
{
    /// <summary>Gets or sets the logical channel key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord channel name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional channel topic.</summary>
    public string? Topic { get; set; }

    /// <summary>Gets or sets a value indicating whether the channel is an announcement channel.</summary>
    public bool IsAnnouncement { get; set; }

    /// <summary>Gets or sets a value indicating whether normal members are denied sending messages.</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>Gets or sets notification categories routed to this channel by default.</summary>
    public List<DiscordChannelCategory>? Notifications { get; set; }

    /// <summary>Gets or sets a value indicating whether this channel hosts the live server-status embed.</summary>
    public bool ShowsStatus { get; set; }

    /// <summary>Gets or sets a value indicating whether this channel bridges world chat.</summary>
    public bool IsWorldChat { get; set; }
}
