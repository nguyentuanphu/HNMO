// <copyright file="SetupWizardBrandAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Concrete <see cref="ISetupWizardBrandAdapter"/> wired to <see cref="GameNamePlugIn"/>,
/// <see cref="PluginWriteOperations"/>, and <see cref="AdminHostBranding"/>.
/// </summary>
public sealed class SetupWizardBrandAdapter : ISetupWizardBrandAdapter
{
    private readonly IPersistenceContextProvider? _persistence;
    private readonly IDataSource<GameConfiguration>? _configurations;
    private readonly PluginWriteOperations? _pluginOperations;
    private readonly AdminWriteSettings? _writeSettings;
    private readonly IHubFeatureGate? _featureGate;
    private readonly ILogger<SetupWizardBrandAdapter> _logger;

    /// <summary>Initializes a new instance of the <see cref="SetupWizardBrandAdapter"/> class.</summary>
    /// <param name="persistence">Optional persistence context provider.</param>
    /// <param name="configurations">Optional cached game configuration source.</param>
    /// <param name="pluginOperations">Optional audited plug-in write operations.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="writeSettings">Optional admin write settings carrying the active host mode.</param>
    /// <param name="featureGate">Optional Hub feature gate controlling white-label brand access.</param>
    public SetupWizardBrandAdapter(
        IPersistenceContextProvider? persistence = null,
        IDataSource<GameConfiguration>? configurations = null,
        PluginWriteOperations? pluginOperations = null,
        ILogger<SetupWizardBrandAdapter>? logger = null,
        AdminWriteSettings? writeSettings = null,
        IHubFeatureGate? featureGate = null)
    {
        this._persistence = persistence;
        this._configurations = configurations;
        this._pluginOperations = pluginOperations;
        this._writeSettings = writeSettings;
        this._featureGate = featureGate;
        this._logger = logger ?? NullLogger<SetupWizardBrandAdapter>.Instance;
    }

    /// <inheritdoc />
    public async Task<SetupWizardBrandDraft> LoadAsync(CancellationToken cancellationToken = default)
    {
        var draft = new SetupWizardBrandDraft
        {
            HasUnifiedBrandAdapter = true,
        };

        var gate = this._featureGate ?? HubFeatureGate.Default;
        if (!gate.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId) || this._persistence is null)
        {
            return draft;
        }

        try
        {
            var (_, _, saved) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(
                this._persistence,
                typeof(GameNamePlugIn),
                cancellationToken).ConfigureAwait(false);
            if (saved is not null)
            {
                draft.Name = saved.Name ?? string.Empty;
                draft.ShortDescription = saved.ShortDescription ?? string.Empty;
                draft.HasLogo = !string.IsNullOrWhiteSpace(saved.LogoUrl);
                draft.AdminLogoUrl = saved.LogoUrl;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or JsonException)
        {
            this._logger.LogWarning(ex, "Couldn't load GameNameConfiguration via SetupWizardBrandAdapter.");
        }

        return draft;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SaveAsync(
        SetupWizardBrandDraft draft,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var gate = this._featureGate ?? HubFeatureGate.Default;
        if (!gate.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return [HostBrandResolver.DescribeWhiteLabelLock(gate, isVi).Message];
        }

        var name = AdminHostBranding.StripControlAndBidiChars(draft.Name);
        var description = AdminHostBranding.StripControlAndBidiChars(draft.ShortDescription);
        var errors = new List<string>();

        if (name.Length is < 1 or > 60 || HasDisallowedSyntax(name, disallowBackslash: true))
        {
            errors.Add(L(
                isVi,
                "Server name must be 1–60 characters without <, > or \\.",
                "Tên máy chủ phải từ 1–60 ký tự và không chứa <, > hoặc \\."));
        }

        if (description.Length > 200 || HasDisallowedSyntax(description, disallowBackslash: false))
        {
            errors.Add(L(
                isVi,
                "Short description must be up to 200 plain-text characters without < or >.",
                "Mô tả ngắn tối đa 200 ký tự văn bản thuần và không chứa < hoặc >."));
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        draft.Name = name;
        draft.ShortDescription = description;
        draft.HasUnifiedBrandAdapter = true;

        if (this._persistence is null)
        {
            return errors;
        }

        try
        {
            var pluginId = typeof(GameNamePlugIn).GUID;
            var hostMode = this._writeSettings?.HostMode ?? ResolveHostModeFromEnvironment();
            SharedPlugInSettingsAccess.EnsureWriteAllowed(pluginId, hostMode);

            var (exists, _, saved) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(
                this._persistence,
                typeof(GameNamePlugIn),
                cancellationToken).ConfigureAwait(false);
            var next = saved ?? new GameNameConfiguration();
            next.Name = name;
            next.ShortDescription = description;

            var holder = new PlugInConfiguration();
            holder.SetConfiguration(next, null);
            var json = holder.CustomConfiguration ?? "{}";

            var savedOk = false;
            if ((!exists || this._pluginOperations is null) && this._configurations is not null
                && (this._pluginOperations is null || !HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled()))
            {
                var gameConfigId = (await this._configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).GetId();
                using var context = this._persistence.CreateNewContext();
                var gameConfig = await context.GetByIdAsync<GameConfiguration>(gameConfigId, cancellationToken).ConfigureAwait(false);
                if (gameConfig is not null)
                {
                    var existing = gameConfig.PlugInConfigurations.FirstOrDefault(p => p.TypeId == pluginId);
                    if (existing is null)
                    {
                        var created = context.CreateNew<PlugInConfiguration>();
                        created.TypeId = pluginId;
                        created.IsActive = true;
                        created.CustomConfiguration = json;
                        gameConfig.PlugInConfigurations.Add(created);
                    }
                    else
                    {
                        existing.IsActive = true;
                        existing.CustomConfiguration = json;
                    }

                    if (await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                    {
                        await this._configurations.InvalidateAsync().ConfigureAwait(false);
                        try
                        {
                            await SharedPlugInSettingsAccess.UpsertIfSharedAsync(pluginId, true, json, cancellationToken: cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            this._logger.LogCritical(ex, "RECONCILIATION REQUIRED — SetupWizardBrandAdapter committed local PlugInConfiguration for {PluginId} but failed upserting shared setting.", pluginId);
                            throw;
                        }

                        savedOk = true;
                    }
                }
            }
            else if (this._pluginOperations is not null)
            {
                var preview = await this._pluginOperations.ReplaceFromPanelAsync(pluginId, next, json, false, null, cancellationToken).ConfigureAwait(false);
                if (preview["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await this._pluginOperations.ReplaceFromPanelAsync(pluginId, next, json, true, token, cancellationToken).ConfigureAwait(false);
                }

                var (_, currentActive, _) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(
                    this._persistence,
                    typeof(GameNamePlugIn),
                    cancellationToken).ConfigureAwait(false);
                if (!currentActive)
                {
                    var activePreview = await this._pluginOperations.SetActiveAsync(pluginId, true, false, null, cancellationToken).ConfigureAwait(false);
                    if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                    {
                        await this._pluginOperations.SetActiveAsync(pluginId, true, true, activeToken, cancellationToken).ConfigureAwait(false);
                    }
                }

                savedOk = true;
            }

            if (savedOk)
            {
                AdminHostBranding.Invalidate();
            }
            else
            {
                errors.Add(L(
                    isVi,
                    "Brand settings could not be saved right now.",
                    "Không thể lưu cài đặt thương hiệu lúc này."));
            }
        }
        catch (AdminOperationException ex)
        {
            errors.Add(ex.Message);
        }

        return errors;
    }

    private static string L(bool isVi, string en, string vi) => isVi ? vi : en;

    private static bool HasDisallowedSyntax(string value, bool disallowBackslash) =>
        value.Any(c => char.IsControl(c) || c == '<' || c == '>' || (disallowBackslash && c == '\\'));

    private static HnmoHostMode ResolveHostModeFromEnvironment()
        => HnmoHostModeParser.TryParse(Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName), out var mode)
            ? mode
            : HnmoHostMode.AllInOne;
}
