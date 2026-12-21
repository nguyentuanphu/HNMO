// <copyright file="DiscordConfigurationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;

/// <summary>
/// Reads and updates the <c>Discord</c> section of <c>appsettings.json</c> while preserving externally managed keys.
/// </summary>
public sealed class DiscordConfigurationService
{
    private static readonly JsonDocumentOptions ReadDocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _appSettingsPath;
    private readonly IConfiguration _configuration;
    private readonly SemaphoreSlim _fileLock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordConfigurationService"/> class.
    /// </summary>
    /// <param name="appSettingsPath">Path to <c>appsettings.json</c>.</param>
    /// <param name="configuration">Host configuration root.</param>
    public DiscordConfigurationService(string appSettingsPath, IConfiguration configuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appSettingsPath);
        ArgumentNullException.ThrowIfNull(configuration);
        this._appSettingsPath = appSettingsPath;
        this._configuration = configuration;
    }

    /// <summary>
    /// Maps a relative key under <c>Discord</c> (e.g. <c>Bot:Token</c>) to its environment variable name (<c>Discord__Bot__Token</c>).
    /// </summary>
    /// <param name="key">Relative key under <c>Discord</c>.</param>
    /// <returns>The environment variable name.</returns>
    public static string GetEnvironmentKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return $"{DiscordSettings.SectionName}__{key.Replace(":", "__", StringComparison.Ordinal)}";
    }

    /// <summary>
    /// Loads the effective merged <see cref="DiscordSettings"/> from <see cref="IConfiguration"/>.
    /// </summary>
    /// <returns>The bound settings instance.</returns>
    public ValueTask<DiscordSettings> LoadAsync()
    {
        var settings = new DiscordSettings();
        this._configuration.GetSection(DiscordSettings.SectionName).Bind(settings);
        return ValueTask.FromResult(settings);
    }

    /// <summary>
    /// Loads the <see cref="DiscordSettings"/> stored in <c>appsettings.json</c> for editing (excluding external overrides).
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The editable settings instance.</returns>
    public async ValueTask<DiscordSettings> LoadForEditingAsync(CancellationToken cancellationToken = default)
    {
        await this._fileLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = await this.ReadRootObjectAsync(cancellationToken).ConfigureAwait(false);
            if (root[DiscordSettings.SectionName] is not JsonObject discordNode)
            {
                return new DiscordSettings();
            }

            return discordNode.Deserialize<DiscordSettings>(SerializerOptions) ?? new DiscordSettings();
        }
        finally
        {
            this._fileLock.Release();
        }
    }

    /// <summary>
    /// Returns whether the relative key under <c>Discord</c> is supplied by a non-JSON configuration provider (e.g. env var).
    /// </summary>
    /// <param name="relativeKey">Relative key such as <c>Bot:Token</c> or <c>Webhooks:Events</c>.</param>
    /// <returns><see langword="true"/> if externally managed; otherwise <see langword="false"/>.</returns>
    public bool IsDefinedElsewhere(string relativeKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativeKey);
        if (this._configuration is not IConfigurationRoot root)
        {
            return false;
        }

        var fullKey = $"{DiscordSettings.SectionName}:{relativeKey}";
        foreach (var provider in root.Providers)
        {
            if (provider is JsonConfigurationProvider)
            {
                continue;
            }

            if (provider.TryGet(fullKey, out _))
            {
                return true;
            }

            if (provider.GetChildKeys([], fullKey).Any())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates and persists editable fields of <paramref name="settings"/> into <c>appsettings.json</c> without overwriting externally managed keys.
    /// </summary>
    /// <param name="settings">The settings to persist.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException">Thrown when a non-external webhook URL fails strict Discord HTTPS validation (OQ-1).</exception>
    public async ValueTask SaveAsync(DiscordSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var cleaned = CloneAndNormalize(settings);
        ValidateEditableWebhooks(cleaned, this.IsDefinedElsewhere);

        await this._fileLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = await this.ReadRootObjectAsync(cancellationToken).ConfigureAwait(false);
            var existingSection = root[DiscordSettings.SectionName] as JsonObject;
            var target = existingSection?.DeepClone() as JsonObject ?? new JsonObject();

            this.ApplyEditableSection(target, cleaned);
            root[DiscordSettings.SectionName] = target;

            var directory = Path.GetDirectoryName(this._appSettingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = root.ToJsonString(SerializerOptions);
            await File.WriteAllTextAsync(this._appSettingsPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._fileLock.Release();
        }

        if (this._configuration is IConfigurationRoot configRoot)
        {
            configRoot.Reload();
        }
    }

    private static DiscordSettings CloneAndNormalize(DiscordSettings source)
    {
        var copy = new DiscordSettings
        {
            Language = source.Language,
            DisabledNotifications = [.. source.DisabledNotifications],
            EventAnnouncingServerIds = [.. source.EventAnnouncingServerIds],
            MaximumQueuedMessages = source.MaximumQueuedMessages,
            UseBot = source.UseBot,
            Webhooks = [],
            Bot = new DiscordBotSettings
            {
                Token = string.IsNullOrWhiteSpace(source.Bot.Token) ? null : source.Bot.Token,
                GuildId = source.Bot.GuildId,
                StatusChannelId = source.Bot.StatusChannelId,
                Channels = new Dictionary<DiscordChannelCategory, ulong>(source.Bot.Channels),
                LayoutFile = string.IsNullOrWhiteSpace(source.Bot.LayoutFile) ? null : source.Bot.LayoutFile,
                CreateScheduledEvents = source.Bot.CreateScheduledEvents,
                StatusUpdateInterval = source.Bot.StatusUpdateInterval,
                ChatBridge = new DiscordChatBridgeSettings
                {
                    BindingMode = source.Bot.ChatBridge.BindingMode,
                    AllowedDiscordServerIds = [.. source.Bot.ChatBridge.AllowedDiscordServerIds],
                    AutoCreateHostedChannels = source.Bot.ChatBridge.AutoCreateHostedChannels,
                    ReadMessages = source.Bot.ChatBridge.ReadMessages,
                    MaximumMessageLength = source.Bot.ChatBridge.MaximumMessageLength,
                    MaximumMessagesPerMinute = source.Bot.ChatBridge.MaximumMessagesPerMinute,
                },
            },
        };

        foreach (var (category, url) in source.Webhooks)
        {
            if (!string.IsNullOrWhiteSpace(url))
            {
                copy.Webhooks[category] = url.Trim();
            }
        }

        return copy;
    }

    private static void ValidateEditableWebhooks(DiscordSettings settings, Func<string, bool> isExternal)
    {
        foreach (var (category, url) in settings.Webhooks)
        {
            if (isExternal($"Webhooks:{category}"))
            {
                continue;
            }

            if (!DiscordWebhookValidator.IsValid(url))
            {
                var safe = DiscordSecretRedactor.Redact(url, url);
                throw new ArgumentException($"Invalid Discord webhook URL for category '{category}': {safe}", nameof(settings));
            }
        }
    }

    private static void SetOrRemove(JsonObject target, string propertyName, JsonNode? value)
    {
        if (value is null)
        {
            target.Remove(propertyName);
        }
        else
        {
            target[propertyName] = value;
        }
    }

    private static JsonObject EnsureObject(JsonObject parent, string propertyName)
    {
        if (parent[propertyName] is JsonObject existing)
        {
            return existing;
        }

        var created = new JsonObject();
        parent[propertyName] = created;
        return created;
    }

    private async ValueTask<JsonObject> ReadRootObjectAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(this._appSettingsPath))
        {
            return new JsonObject();
        }

        var text = await File.ReadAllTextAsync(this._appSettingsPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new JsonObject();
        }

        return JsonNode.Parse(text, documentOptions: ReadDocumentOptions) as JsonObject ?? new JsonObject();
    }

    private void ApplyEditableSection(JsonObject target, DiscordSettings settings)
    {
        if (!this.IsDefinedElsewhere(nameof(DiscordSettings.Language)))
        {
            target[nameof(DiscordSettings.Language)] = settings.Language;
        }

        if (!this.IsDefinedElsewhere(nameof(DiscordSettings.DisabledNotifications)))
        {
            target[nameof(DiscordSettings.DisabledNotifications)] = JsonSerializer.SerializeToNode(settings.DisabledNotifications, SerializerOptions);
        }

        if (!this.IsDefinedElsewhere(nameof(DiscordSettings.EventAnnouncingServerIds)))
        {
            target[nameof(DiscordSettings.EventAnnouncingServerIds)] = JsonSerializer.SerializeToNode(settings.EventAnnouncingServerIds, SerializerOptions);
        }

        if (!this.IsDefinedElsewhere(nameof(DiscordSettings.MaximumQueuedMessages)))
        {
            target[nameof(DiscordSettings.MaximumQueuedMessages)] = settings.MaximumQueuedMessages;
        }

        if (!this.IsDefinedElsewhere(nameof(DiscordSettings.UseBot)))
        {
            SetOrRemove(target, nameof(DiscordSettings.UseBot), settings.UseBot is { } useBot ? JsonValue.Create(useBot) : null);
        }

        var webhooksObj = EnsureObject(target, nameof(DiscordSettings.Webhooks));
        foreach (var category in Enum.GetValues<DiscordChannelCategory>())
        {
            var key = category.ToString();
            if (this.IsDefinedElsewhere($"Webhooks:{key}"))
            {
                webhooksObj.Remove(key);
                continue;
            }

            if (settings.Webhooks.TryGetValue(category, out var url) && !string.IsNullOrWhiteSpace(url))
            {
                webhooksObj[key] = url;
            }
            else
            {
                webhooksObj.Remove(key);
            }
        }

        var botObj = EnsureObject(target, nameof(DiscordSettings.Bot));
        botObj.Remove(nameof(DiscordBotSettings.IsEnabled));
        target.Remove(nameof(DiscordSettings.IsNotificationEnabled));

        if (!this.IsDefinedElsewhere("Bot:Token"))
        {
            SetOrRemove(botObj, nameof(DiscordBotSettings.Token), settings.Bot.Token is null ? null : JsonValue.Create(settings.Bot.Token));
        }
        else
        {
            botObj.Remove(nameof(DiscordBotSettings.Token));
        }

        if (!this.IsDefinedElsewhere("Bot:GuildId"))
        {
            SetOrRemove(botObj, nameof(DiscordBotSettings.GuildId), settings.Bot.GuildId is { } guildId ? JsonValue.Create(guildId) : null);
        }

        if (!this.IsDefinedElsewhere("Bot:StatusChannelId"))
        {
            SetOrRemove(botObj, nameof(DiscordBotSettings.StatusChannelId), settings.Bot.StatusChannelId is { } statusId ? JsonValue.Create(statusId) : null);
        }

        if (!this.IsDefinedElsewhere("Bot:LayoutFile"))
        {
            SetOrRemove(botObj, nameof(DiscordBotSettings.LayoutFile), settings.Bot.LayoutFile is null ? null : JsonValue.Create(settings.Bot.LayoutFile));
        }

        if (!this.IsDefinedElsewhere("Bot:CreateScheduledEvents"))
        {
            botObj[nameof(DiscordBotSettings.CreateScheduledEvents)] = settings.Bot.CreateScheduledEvents;
        }

        if (!this.IsDefinedElsewhere("Bot:StatusUpdateInterval"))
        {
            botObj[nameof(DiscordBotSettings.StatusUpdateInterval)] = settings.Bot.StatusUpdateInterval.ToString();
        }

        var channelsObj = EnsureObject(botObj, nameof(DiscordBotSettings.Channels));
        foreach (var category in Enum.GetValues<DiscordChannelCategory>())
        {
            var key = category.ToString();
            if (this.IsDefinedElsewhere($"Bot:Channels:{key}"))
            {
                channelsObj.Remove(key);
                continue;
            }

            if (settings.Bot.Channels.TryGetValue(category, out var channelId))
            {
                channelsObj[key] = channelId;
            }
            else
            {
                channelsObj.Remove(key);
            }
        }

        var bridgeObj = EnsureObject(botObj, nameof(DiscordBotSettings.ChatBridge));
        if (!this.IsDefinedElsewhere("Bot:ChatBridge:BindingMode"))
        {
            bridgeObj[nameof(DiscordChatBridgeSettings.BindingMode)] = settings.Bot.ChatBridge.BindingMode.ToString();
        }

        if (!this.IsDefinedElsewhere("Bot:ChatBridge:AllowedDiscordServerIds"))
        {
            bridgeObj[nameof(DiscordChatBridgeSettings.AllowedDiscordServerIds)] =
                JsonSerializer.SerializeToNode(settings.Bot.ChatBridge.AllowedDiscordServerIds, SerializerOptions);
        }

        if (!this.IsDefinedElsewhere("Bot:ChatBridge:AutoCreateHostedChannels"))
        {
            bridgeObj[nameof(DiscordChatBridgeSettings.AutoCreateHostedChannels)] = settings.Bot.ChatBridge.AutoCreateHostedChannels;
        }

        if (!this.IsDefinedElsewhere("Bot:ChatBridge:ReadMessages"))
        {
            bridgeObj[nameof(DiscordChatBridgeSettings.ReadMessages)] = settings.Bot.ChatBridge.ReadMessages;
        }

        if (!this.IsDefinedElsewhere("Bot:ChatBridge:MaximumMessageLength"))
        {
            bridgeObj[nameof(DiscordChatBridgeSettings.MaximumMessageLength)] = settings.Bot.ChatBridge.MaximumMessageLength;
        }

        if (!this.IsDefinedElsewhere("Bot:ChatBridge:MaximumMessagesPerMinute"))
        {
            bridgeObj[nameof(DiscordChatBridgeSettings.MaximumMessagesPerMinute)] = settings.Bot.ChatBridge.MaximumMessagesPerMinute;
        }
    }
}
