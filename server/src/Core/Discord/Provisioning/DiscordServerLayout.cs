// <copyright file="DiscordServerLayout.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.IO;
using System.Text.Json;

/// <summary>
/// Validated Discord server blueprint defining roles, categories, channels, and routing flags.
/// </summary>
public sealed class DiscordServerLayout
{
    /// <summary>Logical manifest resource identifier for the embedded default layout JSON.</summary>
    public const string DefaultResourceName = "HNMO.Discord.Provisioning.DefaultLayout.json";

    private const string InvalidLayoutPrefix = "The Discord server layout is invalid: ";

    private static readonly JsonDocumentOptions DomParseSettings = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordServerLayout"/> class.
    /// </summary>
    /// <param name="roles">Provisioned role blueprints.</param>
    /// <param name="categories">Provisioned category blueprints.</param>
    public DiscordServerLayout(
        IReadOnlyList<HnmoDiscordRoleBlueprint>? roles = null,
        IReadOnlyList<HnmoDiscordCategoryBlueprint>? categories = null)
    {
        this.Roles = roles ?? [];
        this.Categories = categories ?? [];
    }

    /// <summary>Gets the ordered role blueprints.</summary>
    public IReadOnlyList<HnmoDiscordRoleBlueprint> Roles { get; }

    /// <summary>Gets the ordered category blueprints.</summary>
    public IReadOnlyList<HnmoDiscordCategoryBlueprint> Categories { get; }

    /// <summary>
    /// Loads and validates the embedded default layout (<c>HNMO.Discord.Provisioning.DefaultLayout.json</c>).
    /// </summary>
    /// <returns>The validated default server layout.</returns>
    public static DiscordServerLayout LoadDefault()
    {
        using var resourceStream = typeof(DiscordServerLayout).Assembly.GetManifestResourceStream(DefaultResourceName)
            ?? throw new InvalidOperationException($"Missing embedded layout resource '{DefaultResourceName}'.");
        return Parse(resourceStream);
    }

    /// <summary>
    /// Loads and validates a server layout file from disk, honoring secondary-realm override paths when present.
    /// </summary>
    /// <param name="path">Configured layout file path.</param>
    /// <param name="realmProfile">Optional realm profile for secondary-realm file resolution.</param>
    /// <returns>The validated server layout.</returns>
    public static DiscordServerLayout LoadFromFile(string path, DiscordRealmProfile? realmProfile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var effectivePath = realmProfile?.ResolveLayoutPath(path) ?? path;
        var rawBytes = File.ReadAllBytes(effectivePath);
        using var dom = JsonDocument.Parse(rawBytes, DomParseSettings);
        return BuildFromDomRoot(dom.RootElement);
    }

    /// <summary>
    /// Parses and validates a layout JSON stream.
    /// </summary>
    /// <param name="stream">UTF-8 JSON stream.</param>
    /// <returns>The validated server layout.</returns>
    public static DiscordServerLayout Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var dom = JsonDocument.Parse(stream, DomParseSettings);
        return BuildFromDomRoot(dom.RootElement);
    }

    /// <summary>
    /// Parses and validates a layout JSON document string.
    /// </summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The validated server layout.</returns>
    public static DiscordServerLayout Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var dom = JsonDocument.Parse(json, DomParseSettings);
        return BuildFromDomRoot(dom.RootElement);
    }

    /// <summary>
    /// Resolves the Discord display name for <paramref name="roleKey"/> (case-insensitive), or <see langword="null"/>.
    /// </summary>
    /// <param name="roleKey">Logical role key such as <c>gm</c> or <c>linked</c>.</param>
    /// <returns>Matching role display name, or <see langword="null"/>.</returns>
    public string? GetRoleName(string roleKey)
    {
        foreach (var entry in this.Roles)
        {
            if (string.Equals(entry.Key, roleKey, StringComparison.OrdinalIgnoreCase))
            {
                return entry.Name;
            }
        }

        return null;
    }

    /// <summary>
    /// Verifies non-empty identifiers, case-insensitive uniqueness, and role reference integrity.
    /// </summary>
    public void Validate()
    {
        var roleIndex = new CatalogUniquenessIndex("role");
        foreach (var roleBlueprint in this.Roles)
        {
            roleIndex.RecordEntry(roleBlueprint.Key, roleBlueprint.Name);
        }

        var categoryIndex = new CatalogUniquenessIndex("category");
        var channelIndex = new CatalogUniquenessIndex("channel");

        foreach (var categoryBlueprint in this.Categories)
        {
            categoryIndex.RecordEntry(categoryBlueprint.Key, categoryBlueprint.Name);

            if (categoryBlueprint.VisibleTo is { Count: > 0 } permittedRoleKeys)
            {
                foreach (var targetRoleKey in permittedRoleKeys)
                {
                    if (!roleIndex.HasKey(targetRoleKey))
                    {
                        throw CreateSchemaError($"The category '{categoryBlueprint.Key}' refers to the unknown role '{targetRoleKey}'.");
                    }
                }
            }

            foreach (var channelBlueprint in categoryBlueprint.Channels)
            {
                channelIndex.RecordEntry(channelBlueprint.Key, channelBlueprint.Name);
            }
        }
    }

    private static DiscordServerLayout BuildFromDomRoot(JsonElement rootNode)
    {
        if (rootNode.ValueKind != JsonValueKind.Object)
        {
            throw CreateSchemaError("The document is empty.");
        }

        var parsedRoles = TryFindProperty(rootNode, "roles", out var rolesArray) && rolesArray.ValueKind == JsonValueKind.Array
            ? ReadRoleBlueprints(rolesArray)
            : [];

        var parsedCategories = TryFindProperty(rootNode, "categories", out var categoriesArray) && categoriesArray.ValueKind == JsonValueKind.Array
            ? ReadCategoryBlueprints(categoriesArray)
            : [];

        var blueprint = new DiscordServerLayout(parsedRoles, parsedCategories);
        blueprint.Validate();
        return blueprint;
    }

    private static List<HnmoDiscordRoleBlueprint> ReadRoleBlueprints(JsonElement arrayNode)
    {
        var list = new List<HnmoDiscordRoleBlueprint>(arrayNode.GetArrayLength());
        foreach (var item in arrayNode.EnumerateArray())
        {
            list.Add(new HnmoDiscordRoleBlueprint(
                ReadOptionalText(item, "key") ?? string.Empty,
                ReadOptionalText(item, "name") ?? string.Empty,
                ReadOptionalText(item, "color"),
                ReadBooleanFlag(item, "isHoisted")));
        }

        return list;
    }

    private static List<HnmoDiscordCategoryBlueprint> ReadCategoryBlueprints(JsonElement arrayNode)
    {
        var list = new List<HnmoDiscordCategoryBlueprint>(arrayNode.GetArrayLength());
        foreach (var item in arrayNode.EnumerateArray())
        {
            IReadOnlyList<string>? visibleRoles = null;
            if (TryFindProperty(item, "visibleTo", out var visNode) && visNode.ValueKind == JsonValueKind.Array)
            {
                var keys = new List<string>(visNode.GetArrayLength());
                foreach (var roleNode in visNode.EnumerateArray())
                {
                    keys.Add(roleNode.GetString() ?? string.Empty);
                }

                visibleRoles = keys;
            }

            var nestedChannels = TryFindProperty(item, "channels", out var chArray) && chArray.ValueKind == JsonValueKind.Array
                ? ReadChannelBlueprints(chArray)
                : [];

            list.Add(new HnmoDiscordCategoryBlueprint(
                ReadOptionalText(item, "key") ?? string.Empty,
                ReadOptionalText(item, "name") ?? string.Empty,
                visibleRoles,
                nestedChannels));
        }

        return list;
    }

    private static List<HnmoDiscordChannelBlueprint> ReadChannelBlueprints(JsonElement arrayNode)
    {
        var list = new List<HnmoDiscordChannelBlueprint>(arrayNode.GetArrayLength());
        foreach (var item in arrayNode.EnumerateArray())
        {
            IReadOnlyList<DiscordChannelCategory>? mappedCategories = null;
            if (TryFindProperty(item, "notifications", out var notifNode) && notifNode.ValueKind == JsonValueKind.Array)
            {
                var parsed = new List<DiscordChannelCategory>(notifNode.GetArrayLength());
                foreach (var catElement in notifNode.EnumerateArray())
                {
                    parsed.Add(ParseCategoryToken(catElement));
                }

                mappedCategories = parsed;
            }

            list.Add(new HnmoDiscordChannelBlueprint(
                ReadOptionalText(item, "key") ?? string.Empty,
                ReadOptionalText(item, "name") ?? string.Empty,
                ReadOptionalText(item, "topic"),
                ReadBooleanFlag(item, "isAnnouncement"),
                ReadBooleanFlag(item, "isReadOnly"),
                mappedCategories,
                ReadBooleanFlag(item, "showsStatus"),
                ReadBooleanFlag(item, "isWorldChat")));
        }

        return list;
    }

    private static DiscordChannelCategory ParseCategoryToken(JsonElement token)
    {
        if (token.ValueKind == JsonValueKind.String
            && Enum.TryParse<DiscordChannelCategory>(token.GetString(), ignoreCase: true, out var named))
        {
            return named;
        }

        if (token.ValueKind == JsonValueKind.Number && token.TryGetInt32(out var numeric)
            && Enum.IsDefined((DiscordChannelCategory)numeric))
        {
            return (DiscordChannelCategory)numeric;
        }

        throw new JsonException($"Unsupported Discord notification category token '{token}'.");
    }

    private static bool TryFindProperty(JsonElement container, string targetName, out JsonElement matchedValue)
    {
        if (container.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in container.EnumerateObject())
            {
                if (string.Equals(prop.Name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    matchedValue = prop.Value;
                    return true;
                }
            }
        }

        matchedValue = default;
        return false;
    }

    private static string? ReadOptionalText(JsonElement container, string fieldName) =>
        TryFindProperty(container, fieldName, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;

    private static bool ReadBooleanFlag(JsonElement container, string fieldName) =>
        TryFindProperty(container, fieldName, out var val) && val.ValueKind is JsonValueKind.True or JsonValueKind.False
        && val.GetBoolean();

    private static InvalidOperationException CreateSchemaError(string reasonText) =>
        new(string.Concat(InvalidLayoutPrefix, reasonText));

    private static bool HasNonBlankCharacters(string? candidate) => !string.IsNullOrWhiteSpace(candidate);

    private readonly struct CatalogUniquenessIndex(string entityKind)
    {
        private readonly Dictionary<string, byte> _registeredKeys = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, byte> _registeredNames = new(StringComparer.OrdinalIgnoreCase);

        public void RecordEntry(string candidateKey, string candidateName)
        {
            if (!HasNonBlankCharacters(candidateKey) || !HasNonBlankCharacters(candidateName))
            {
                throw CreateSchemaError($"Every {entityKind} needs a key and a name.");
            }

            if (!this._registeredKeys.TryAdd(candidateKey, 1))
            {
                throw CreateSchemaError($"The {entityKind} key '{candidateKey}' isn't unique.");
            }

            if (!this._registeredNames.TryAdd(candidateName, 1))
            {
                throw CreateSchemaError($"The {entityKind} name '{candidateName}' of '{candidateKey}' isn't unique.");
            }
        }

        public bool HasKey(string roleKey) =>
            HasNonBlankCharacters(roleKey) && this._registeredKeys.ContainsKey(roleKey);
    }
}

/// <summary>
/// Immutable blueprint for a Discord server role provisioned by HNMO.
/// </summary>
/// <param name="Key">Logical role identifier (e.g. <c>gm</c>, <c>linked</c>).</param>
/// <param name="Name">Discord role display label.</param>
/// <param name="Color">Optional hex RGB string (e.g. <c>#E67E22</c>).</param>
/// <param name="IsHoisted">Whether members holding this role are displayed separately.</param>
public sealed record HnmoDiscordRoleBlueprint(
    string Key,
    string Name,
    string? Color = null,
    bool IsHoisted = false);

/// <summary>
/// Immutable blueprint for a Discord text or announcement channel inside a category.
/// </summary>
/// <param name="Key">Logical channel identifier.</param>
/// <param name="Name">Discord channel slug name.</param>
/// <param name="Topic">Optional channel topic text.</param>
/// <param name="IsAnnouncement">Whether provisioned as a Discord news/announcement channel.</param>
/// <param name="IsReadOnly">Whether standard users are denied message posting.</param>
/// <param name="Notifications">Optional notification categories routed here by default.</param>
/// <param name="ShowsStatus">Whether this channel hosts the live server-status embed.</param>
/// <param name="IsWorldChat">Whether this channel bridges in-game world chat.</param>
public sealed record HnmoDiscordChannelBlueprint(
    string Key,
    string Name,
    string? Topic = null,
    bool IsAnnouncement = false,
    bool IsReadOnly = false,
    IReadOnlyList<DiscordChannelCategory>? Notifications = null,
    bool ShowsStatus = false,
    bool IsWorldChat = false);

/// <summary>
/// Immutable blueprint for a Discord category grouping channels and optional role visibility gates.
/// </summary>
/// <param name="Key">Logical category identifier.</param>
/// <param name="Name">Discord category display title.</param>
/// <param name="VisibleTo">Optional role keys restricting private category visibility.</param>
/// <param name="Channels">Ordered channel blueprints inside this category.</param>
public sealed record HnmoDiscordCategoryBlueprint(
    string Key,
    string Name,
    IReadOnlyList<string>? VisibleTo,
    IReadOnlyList<HnmoDiscordChannelBlueprint> Channels);
