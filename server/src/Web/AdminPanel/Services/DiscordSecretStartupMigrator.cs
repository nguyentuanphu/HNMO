// <copyright file="DiscordSecretStartupMigrator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Idempotently encrypts any pre-existing plaintext Discord webhook URLs and bot tokens once at startup
/// across <c>appsettings.json</c> (<see cref="DiscordConfigurationService"/>) and <see cref="PlugInConfiguration"/>
/// rows (<see cref="EventAlertsPlugIn"/>, <see cref="BugReportsPlugIn"/>), writing one audit log line without
/// secret material when any field is migrated. Never crashes startup if storage or keys are not ready yet.
/// </summary>
public sealed class DiscordSecretStartupMigrator : IHostedService
{
    private static readonly TimeSpan DatabaseMigrationTimeout = TimeSpan.FromSeconds(15);

    private static readonly JsonSerializerOptions PluginJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly (Guid TypeId, string PropertyName, string Context, string AuditName)[] PluginTargets =
    [
        (typeof(EventAlertsPlugIn).GUID, nameof(EventAlertsConfiguration.DiscordWebhookUrl), WebhookSecretProtection.EventAlertsWebhookContext, "EventAlertsPlugIn.DiscordWebhookUrl"),
        (typeof(BugReportsPlugIn).GUID, nameof(BugReportsConfiguration.DeveloperWebhookUrl), WebhookSecretProtection.BugReportsWebhookContext, "BugReportsPlugIn.DeveloperWebhookUrl"),
    ];

    private readonly DiscordConfigurationService? _discordConfig;
    private readonly IWebhookSecretProtector? _secretProtector;
    private readonly IPersistenceContextProvider? _persistenceContextProvider;
    private readonly ILogger<DiscordSecretStartupMigrator> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordSecretStartupMigrator"/> class.
    /// </summary>
    /// <param name="discordConfig">Optional Discord configuration file service.</param>
    /// <param name="secretProtector">Optional webhook secret protector.</param>
    /// <param name="persistenceContextProvider">Optional persistence context provider for plugin configuration rows.</param>
    /// <param name="logger">Logger for audit and warning records (never logs secret values).</param>
    public DiscordSecretStartupMigrator(
        DiscordConfigurationService? discordConfig,
        IWebhookSecretProtector? secretProtector,
        IPersistenceContextProvider? persistenceContextProvider,
        ILogger<DiscordSecretStartupMigrator> logger)
    {
        this._discordConfig = discordConfig;
        this._secretProtector = secretProtector;
        this._persistenceContextProvider = persistenceContextProvider;
        this._logger = logger;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await this.MigrateOnceAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Runs the one-shot idempotent migration across <c>appsettings.json</c> and plugin configurations.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names of migrated fields (empty when nothing needed encryption).</returns>
    public async Task<IReadOnlyList<string>> MigrateOnceAsync(CancellationToken cancellationToken = default)
    {
        var protector = this._secretProtector ?? WebhookSecretProtection.Current;
        if (protector is null)
        {
            this._logger.LogWarning("Skipping startup encryption of legacy plaintext Discord secrets because no webhook secret protector is configured.");
            return [];
        }

        WebhookSecretProtection.Configure(protector);
        var migrated = new List<string>();

        if (this._discordConfig is not null)
        {
            try
            {
                var fileMigrated = await this._discordConfig.EncryptLegacyPlaintextSecretsAsync(cancellationToken).ConfigureAwait(false);
                migrated.AddRange(fileMigrated);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or CryptographicException)
            {
                this._logger.LogWarning(ex, "Could not encrypt legacy plaintext Discord secrets in appsettings.json at startup; will retry next start.");
            }
        }

        if (this._persistenceContextProvider is not null)
        {
            try
            {
                using var dbCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                dbCts.CancelAfter(DatabaseMigrationTimeout);
                var pluginMigrated = await this.EncryptPluginSecretsAsync(protector, dbCts.Token).ConfigureAwait(false);
                migrated.AddRange(pluginMigrated);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                this._logger.LogWarning("Timed out encrypting legacy plaintext Discord plugin secrets at startup; will retry next start.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogWarning(ex, "Could not encrypt legacy plaintext Discord plugin secrets at startup (database may not be ready yet); will retry next start.");
            }
        }

        if (migrated.Count > 0)
        {
            this._logger.LogInformation(
                "Audit: encrypted {Count} legacy plaintext Discord secret(s) at startup ({Targets}).",
                migrated.Count,
                string.Join(", ", migrated));
        }

        return migrated;
    }

    private async Task<List<string>> EncryptPluginSecretsAsync(IWebhookSecretProtector protector, CancellationToken cancellationToken)
    {
        var migrated = new List<string>();
        using var context = this._persistenceContextProvider!.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var rows = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
        cancellationToken.ThrowIfCancellationRequested();

        var changed = false;
        foreach (var target in PluginTargets)
        {
            foreach (var row in rows.Where(r => r.TypeId == target.TypeId))
            {
                if (string.IsNullOrWhiteSpace(row.CustomConfiguration))
                {
                    continue;
                }

                JsonObject? obj;
                try
                {
                    obj = JsonNode.Parse(row.CustomConfiguration) as JsonObject;
                }
                catch (JsonException ex)
                {
                    this._logger.LogWarning(ex, "Skipping malformed JSON in PlugInConfiguration {TypeId} during startup Discord secret migration.", target.TypeId);
                    continue;
                }

                if (obj is null)
                {
                    continue;
                }

                var matchedKey = obj
                    .Select(kvp => kvp.Key)
                    .FirstOrDefault(k => string.Equals(k, target.PropertyName, StringComparison.OrdinalIgnoreCase));
                if (matchedKey is null
                    || obj[matchedKey] is not JsonValue valueNode
                    || !valueNode.TryGetValue<string>(out var raw)
                    || string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var trimmed = raw.Trim();
                if (WebhookSecretProtection.IsProtected(trimmed))
                {
                    continue;
                }

                obj[matchedKey] = protector.Protect(trimmed, target.Context);
                row.CustomConfiguration = obj.ToJsonString(PluginJsonOptions);
                migrated.Add(target.AuditName);
                changed = true;
            }
        }

        if (changed)
        {
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        return migrated;
    }
}
