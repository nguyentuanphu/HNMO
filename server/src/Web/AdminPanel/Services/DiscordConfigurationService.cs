// <copyright file="DiscordConfigurationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Discord;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Nito.AsyncEx;

/// <summary>
/// Reads and writes the settings of the Discord integration, which are the
/// <see cref="DiscordSettings.SectionName"/> section of the <c>appsettings.json</c> of the server process.
/// </summary>
/// <remarks>
/// The configuration file is watched by the server, and the <see cref="DiscordIntegration"/> restarts
/// itself with the saved settings. Settings which are also defined by environment variables or other
/// configuration sources take their values from there; they can't be changed in the file.
/// </remarks>
public class DiscordConfigurationService
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // The computed properties, like DiscordBotSettings.IsEnabled, are not settings.
        IgnoreReadOnlyProperties = true,
        Converters = { new JsonStringEnumConverter() },

        // The file is edited by humans, too - so we don't escape characters like '+' or '<'.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly AsyncLock _lock = new();
    private readonly IConfiguration _configuration;
    private readonly IWebhookSecretProtector? _secretProtector;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordConfigurationService"/> class.
    /// </summary>
    /// <param name="filePath">The path of the configuration file.</param>
    /// <param name="configuration">The configuration of the server process, which includes the file.</param>
    /// <param name="secretProtector">Optional protector encrypting webhook URLs and bot tokens at rest.</param>
    public DiscordConfigurationService(string filePath, IConfiguration configuration, IWebhookSecretProtector? secretProtector = null)
    {
        this.FilePath = filePath;
        this._configuration = configuration;
        this._secretProtector = secretProtector;
    }

    /// <summary>
    /// Gets the path of the configuration file.
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// Loads the settings which are stored in the configuration file.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings of the file.</returns>
    /// <exception cref="IOException">When the file couldn't be read.</exception>
    /// <exception cref="JsonException">When the file doesn't contain a valid JSON object.</exception>
    public async ValueTask<DiscordSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        using var l = await this._lock.LockAsync(cancellationToken).ConfigureAwait(false);
        var root = await this.ReadRootAsync(cancellationToken).ConfigureAwait(false);
        if (root[DiscordSettings.SectionName] is not JsonObject section)
        {
            return new DiscordSettings();
        }

        // The settings are bound like the server binds them, so that both understand the file in the same way.
        DiscordSettings loaded;
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(new JsonObject { [DiscordSettings.SectionName] = section.DeepClone() }.ToJsonString()));
            loaded = new ConfigurationBuilder()
                       .AddJsonStream(stream)
                       .Build()
                       .GetSection(DiscordSettings.SectionName)
                       .Get<DiscordSettings>()
                   ?? new DiscordSettings();
        }
        catch (JsonException ex)
        {
            throw new JsonException(DiscordSecretRedactor.Redact(ex.Message));
        }
        catch (FormatException ex)
        {
            throw new FormatException(DiscordSecretRedactor.Redact(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(DiscordSecretRedactor.FormatException(ex));
        }

        this.UnprotectSecrets(loaded);
        return loaded;
    }

    /// <summary>
    /// Saves the settings into the configuration file, and keeps the rest of it unchanged.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="IOException">When the file couldn't be read or written.</exception>
    /// <exception cref="JsonException">When the file doesn't contain a valid JSON object.</exception>
    public async ValueTask SaveAsync(DiscordSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        RemoveEmptyEntries(settings);
        using (await this._lock.LockAsync(cancellationToken).ConfigureAwait(false))
        {
            var root = await this.ReadRootAsync(cancellationToken).ConfigureAwait(false);
            var existingSection = root[DiscordSettings.SectionName] as JsonObject;
            this.ValidateWebhooks(settings, existingSection);
            var updated = JsonSerializer.SerializeToNode(settings, SerializerOptions)!.AsObject();
            this.CopyManagedValues(updated, existingSection ?? new JsonObject());
            this.ProtectEditableSecrets(updated, existingSection);
            root[DiscordSettings.SectionName] = updated;

            // We overwrite the file in place instead of replacing it with a new one,
            // because it may be a single file which is mounted into a docker container.
            var json = root.ToJsonString(SerializerOptions) + Environment.NewLine;
            await File.WriteAllTextAsync(this.FilePath, json, cancellationToken).ConfigureAwait(false);
        }

        // The file is watched, too, but this way the changes take effect without its delay.
        (this._configuration as IConfigurationRoot)?.Reload();
    }

    /// <summary>
    /// Determines if a setting is defined by another source than the configuration file, e.g. an environment
    /// variable, which takes precedence over the file.
    /// </summary>
    /// <param name="key">The key of the setting, relative to the section, e.g. <c>Bot:Token</c>.</param>
    /// <returns><c>true</c>, if the setting is defined by another source.</returns>
    public bool IsDefinedElsewhere(string key)
    {
        if (this._configuration is not IConfigurationRoot root)
        {
            return false;
        }

        var fullKey = ConfigurationPath.Combine(DiscordSettings.SectionName, key);
        var fileName = Path.GetFileName(this.FilePath);
        foreach (var provider in root.Providers.Reverse())
        {
            if (provider.TryGet(fullKey, out _)
                || provider.TryGet(ConfigurationPath.Combine(fullKey, "0"), out _)
                || provider.GetChildKeys([], fullKey).Any())
            {
                return provider is not JsonConfigurationProvider { Source.Path: { } path }
                       || !string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    /// <summary>
    /// Loads editable file settings with effective values for fields managed elsewhere.
    /// Saving restores those fields from the original file, so environment secrets are never copied into it.
    /// </summary>
    /// <returns>The settings as they should be displayed.</returns>
    public ValueTask<DiscordSettings> LoadForEditingAsync() => this.LoadForEditingAsync(CancellationToken.None);

    /// <summary>
    /// Loads editable settings using the supplied cancellation token.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings as they should be displayed.</returns>
    public async ValueTask<DiscordSettings> LoadForEditingAsync(CancellationToken cancellationToken)
    {
        var fileSettings = await this.LoadAsync(cancellationToken).ConfigureAwait(false);
        DiscordSettings effective;
        try
        {
            effective = this._configuration.GetSection(DiscordSettings.SectionName).Get<DiscordSettings>() ?? new DiscordSettings();
        }
        catch (FormatException ex)
        {
            throw new FormatException(DiscordSecretRedactor.Redact(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(DiscordSecretRedactor.FormatException(ex));
        }

        var editable = JsonSerializer.SerializeToNode(fileSettings, SerializerOptions)!.AsObject();
        this.CopyManagedValues(editable, JsonSerializer.SerializeToNode(effective, SerializerOptions)!.AsObject());
        return editable.Deserialize<DiscordSettings>(SerializerOptions)!;
    }

    /// <summary>
    /// Gets the configuration key an operator can use to change a managed field.
    /// </summary>
    /// <param name="key">The key relative to the Discord section.</param>
    /// <returns>The environment-variable form of the key.</returns>
    public string GetEnvironmentKey(string key) => ConfigurationPath.Combine(DiscordSettings.SectionName, key).Replace(":", "__", StringComparison.Ordinal);

    /// <summary>
    /// One-shot idempotent migration that encrypts any legacy plaintext Discord webhook URLs and bot tokens
    /// stored in <see cref="FilePath"/> (skipping fields defined by environment variables or other providers).
    /// Writes the file only when at least one field was encrypted, and returns only the migrated field names.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Names of migrated fields (empty when nothing needed encryption).</returns>
    public async Task<IReadOnlyList<string>> EncryptLegacyPlaintextSecretsAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(this.FilePath))
        {
            return [];
        }

        var protector = this._secretProtector ?? WebhookSecretProtection.Current;
        if (protector is null)
        {
            throw new InvalidOperationException("No webhook secret protector is configured; skipping legacy Discord secret migration.");
        }

        var migrated = new List<string>();
        using (await this._lock.LockAsync(cancellationToken).ConfigureAwait(false))
        {
            var root = await this.ReadRootAsync(cancellationToken).ConfigureAwait(false);
            if (root[DiscordSettings.SectionName] is not JsonObject section)
            {
                return migrated;
            }

            if (section["Webhooks"] is JsonObject webhooks)
            {
                foreach (var key in webhooks.Select(entry => entry.Key).ToList())
                {
                    if (this.IsDefinedElsewhere(ConfigurationPath.Combine("Webhooks", key)))
                    {
                        continue;
                    }

                    if (webhooks[key] is JsonValue val
                        && val.TryGetValue<string>(out var raw)
                        && !string.IsNullOrWhiteSpace(raw)
                        && !WebhookSecretProtection.IsProtected(raw.Trim()))
                    {
                        webhooks[key] = protector.Protect(raw.Trim(), WebhookSecretProtection.DiscordWebhookContext);
                        migrated.Add($"Discord:Webhooks:{key}");
                    }
                }
            }

            if (!this.IsDefinedElsewhere("Bot:Token")
                && section["Bot"] is JsonObject bot
                && bot["Token"] is JsonValue tokenVal
                && tokenVal.TryGetValue<string>(out var token)
                && !string.IsNullOrWhiteSpace(token)
                && !WebhookSecretProtection.IsProtected(token.Trim()))
            {
                bot["Token"] = protector.Protect(token.Trim(), WebhookSecretProtection.DiscordBotTokenContext);
                migrated.Add("Discord:Bot:Token");
            }

            if (migrated.Count == 0)
            {
                return migrated;
            }

            var json = root.ToJsonString(SerializerOptions) + Environment.NewLine;
            await File.WriteAllTextAsync(this.FilePath, json, cancellationToken).ConfigureAwait(false);
        }

        (this._configuration as IConfigurationRoot)?.Reload();
        return migrated;
    }

    private static void RemoveEmptyEntries(DiscordSettings settings)
    {
        foreach (var category in settings.Webhooks.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => entry.Key).ToList())
        {
            settings.Webhooks.Remove(category);
        }

        if (string.IsNullOrWhiteSpace(settings.Bot.Token))
        {
            settings.Bot.Token = null;
        }

        if (string.IsNullOrWhiteSpace(settings.Bot.LayoutFile))
        {
            settings.Bot.LayoutFile = null;
        }
    }

    private static JsonObject ParseObject(string json)
    {
        try
        {
            return JsonNode.Parse(json, documentOptions: DocumentOptions) as JsonObject
                   ?? throw new JsonException("The JSON is not an object.");
        }
        catch (JsonException ex)
        {
            throw new JsonException(DiscordSecretRedactor.Redact(ex.Message));
        }
    }

    private void ValidateWebhooks(DiscordSettings settings, JsonObject? existingSection)
    {
        var existingWebhooks = existingSection?["Webhooks"] as JsonObject;
        foreach (var (category, url) in settings.Webhooks.ToList())
        {
            if (this.IsDefinedElsewhere($"Webhooks:{category}"))
            {
                continue;
            }

            if (WebhookSecretProtection.IsProtected(url)
                && existingWebhooks?[category.ToString()] is JsonValue stored
                && stored.TryGetValue<string>(out var storedUrl)
                && string.Equals(url, storedUrl, StringComparison.Ordinal))
            {
                // The stored webhook can't be decrypted at the moment. It's kept as it is, so that the other settings can be saved.
                continue;
            }

            if (!BugReportForwarder.TryValidateDiscordWebhook(url, out _))
            {
                var isVi = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
                throw new HostVisibleException(isVi
                    ? $"URL webhook Discord cho {category} không hợp lệ."
                    : $"The Discord webhook URL for {category} is invalid.");
            }

            settings.Webhooks[category] = url.Trim();
        }
    }

    private void CopyManagedValues(JsonObject target, JsonObject source, string prefix = "")
    {
        foreach (var name in target.Select(entry => entry.Key).Union(source.Select(entry => entry.Key)).ToList())
        {
            var key = string.IsNullOrEmpty(prefix) ? name : ConfigurationPath.Combine(prefix, name);
            if ((target[name] ?? source[name]) is JsonObject)
            {
                if (target[name] is not JsonObject child)
                {
                    child = new JsonObject();
                    target[name] = child;
                }

                this.CopyManagedValues(child, source[name] as JsonObject ?? new JsonObject(), key);
                continue;
            }

            if (!this.IsDefinedElsewhere(key))
            {
                continue;
            }

            if (source[name] is { } value)
            {
                target[name] = value.DeepClone();
            }
            else
            {
                target.Remove(name);
            }
        }
    }

    private void ProtectEditableSecrets(JsonObject section, JsonObject? existingSection)
    {
        var protector = this._secretProtector ?? WebhookSecretProtection.Current;
        var existingWebhooks = existingSection?["Webhooks"] as JsonObject;
        if (section["Webhooks"] is JsonObject webhooks)
        {
            foreach (var key in webhooks.Select(entry => entry.Key).ToList())
            {
                if (this.IsDefinedElsewhere(ConfigurationPath.Combine("Webhooks", key)))
                {
                    continue;
                }

                if (webhooks[key] is JsonValue val && val.TryGetValue<string>(out var raw) && !string.IsNullOrWhiteSpace(raw))
                {
                    var existingRaw = existingWebhooks?[key] is JsonValue ev && ev.TryGetValue<string>(out var es) ? es : null;
                    webhooks[key] = ProtectOrReuseExisting(raw.Trim(), existingRaw, WebhookSecretProtection.DiscordWebhookContext, protector);
                }
            }
        }

        if (!this.IsDefinedElsewhere("Bot:Token")
            && section["Bot"] is JsonObject bot
            && bot["Token"] is JsonValue tokenVal
            && tokenVal.TryGetValue<string>(out var token)
            && !string.IsNullOrWhiteSpace(token))
        {
            var existingToken = existingSection?["Bot"] is JsonObject existingBot
                && existingBot["Token"] is JsonValue etv
                && etv.TryGetValue<string>(out var et)
                    ? et
                    : null;
            bot["Token"] = ProtectOrReuseExisting(token.Trim(), existingToken, WebhookSecretProtection.DiscordBotTokenContext, protector);
        }
    }

    private static string ProtectOrReuseExisting(string candidate, string? existingStored, string context, IWebhookSecretProtector? protector)
    {
        if (!string.IsNullOrEmpty(existingStored) && WebhookSecretProtection.IsProtected(existingStored))
        {
            // Preserve the exact stored ciphertext when round-tripping an unchanged secret (including when undecryptable under a rotated key ring).
            if (string.Equals(candidate, existingStored, StringComparison.Ordinal))
            {
                return existingStored;
            }

            if (protector is not null
                && protector.TryUnprotect(existingStored, context, out var existingPlain)
                && string.Equals(candidate, existingPlain, StringComparison.Ordinal))
            {
                return existingStored;
            }
        }

        if (protector is null)
        {
            throw new InvalidOperationException("No webhook secret protector is configured; refusing to store Discord secrets in plaintext.");
        }

        // Always encrypt newly supplied or changed input, even if it begins with the dp:v1: prefix.
        return protector.Protect(candidate, context);
    }

    private void UnprotectSecrets(DiscordSettings settings)
    {
        var protector = this._secretProtector ?? WebhookSecretProtection.Current;
        foreach (var category in settings.Webhooks.Keys.ToList())
        {
            var raw = settings.Webhooks[category];
            if (WebhookSecretProtection.TryUnprotect(raw, WebhookSecretProtection.DiscordWebhookContext, out var plain, protector))
            {
                settings.Webhooks[category] = plain;
            }
            else if (WebhookSecretProtection.IsProtected(raw))
            {
                // Retain the unreadable ciphertext in memory so saving unrelated fields never silently wipes it;
                // DiscordSetup only checks key presence and uses write-only inputs.
                settings.Webhooks[category] = raw;
            }
        }

        if (!string.IsNullOrEmpty(settings.Bot.Token))
        {
            if (WebhookSecretProtection.TryUnprotect(settings.Bot.Token, WebhookSecretProtection.DiscordBotTokenContext, out var token, protector))
            {
                settings.Bot.Token = token;
            }
        }
    }

    private async ValueTask<JsonObject> ReadRootAsync(CancellationToken cancellationToken)
    {
        var json = await File.ReadAllTextAsync(this.FilePath, cancellationToken).ConfigureAwait(false);
        return ParseObject(json);
    }
}
