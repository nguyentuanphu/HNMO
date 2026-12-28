// <copyright file="DiscordConfigurationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Nito.AsyncEx;

/// <summary>Reads and persists the <c>Discord</c> section of <c>appsettings.json</c> (§2.4, §2.6).</summary>
public sealed class DiscordConfigurationService(string filePath) : IDiscordConfigurationService
{
    /// <summary>Root JSON section name.</summary>
    public const string SectionName = "Discord";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly AsyncLock _gate = new();

    /// <summary>Reads <see cref="DiscordPublisherOptions"/> from <c>appsettings.json</c>.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The options.</returns>
    public async Task<DiscordPublisherOptions> ReadAsync(CancellationToken cancellationToken = default)
    {
        using var lockHandle = await this._gate.LockAsync(cancellationToken).ConfigureAwait(false);
        if (!File.Exists(filePath))
        {
            return new DiscordPublisherOptions();
        }

        var text = await File.ReadAllTextAsync(filePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new DiscordPublisherOptions();
        }

        var root = JsonNode.Parse(text) as JsonObject;
        var section = root?[SectionName];
        return section?.Deserialize<DiscordPublisherOptions>(JsonOptions) ?? new DiscordPublisherOptions();
    }

    /// <summary>Saves <paramref name="options"/> into the <c>Discord</c> section of <c>appsettings.json</c>.</summary>
    /// <param name="options">The options to save.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task SaveAsync(DiscordPublisherOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        using var lockHandle = await this._gate.LockAsync(cancellationToken).ConfigureAwait(false);

        JsonObject root;
        if (File.Exists(filePath))
        {
            var text = await File.ReadAllTextAsync(filePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            root = (string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text) as JsonObject) ?? new JsonObject();
        }
        else
        {
            root = new JsonObject();
        }

        root[SectionName] = JsonSerializer.SerializeToNode(options, JsonOptions);
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllTextAsync(filePath, root.ToJsonString(JsonOptions), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }
}
