// <copyright file="DiscordServerLayout.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord.Provisioning;

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Discord server provisioning layout (§3.2).</summary>
public sealed class DiscordServerLayout
{
    private const string EmbeddedResourceName = "HNMO.Discord.Provisioning.DefaultLayout.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Gets or sets the roles to provision.</summary>
    public List<DiscordRoleDefinition> Roles { get; set; } = [];

    /// <summary>Gets or sets the categories and channels to provision.</summary>
    public List<DiscordCategoryDefinition> Categories { get; set; } = [];

    /// <summary>Loads the embedded <c>DefaultLayout.json</c> (§2.7).</summary>
    /// <returns>The parsed default layout.</returns>
    public static DiscordServerLayout LoadDefault()
    {
        var assembly = typeof(DiscordServerLayout).Assembly;
        using var stream = assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource {EmbeddedResourceName}.");
        return JsonSerializer.Deserialize<DiscordServerLayout>(stream, JsonOptions)
            ?? throw new InvalidOperationException($"Failed to deserialize {EmbeddedResourceName}.");
    }

    /// <summary>Loads a layout JSON file (comments and trailing commas allowed).</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The parsed layout.</returns>
    public static DiscordServerLayout LoadFromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<DiscordServerLayout>(json, JsonOptions)
            ?? throw new InvalidOperationException($"Failed to deserialize Discord layout '{path}'.");
    }
}
