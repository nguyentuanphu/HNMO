// <copyright file="BrandSetupWizardAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Unified <see cref="ISetupWizardBrandAdapter"/> implementation backed by <see cref="HostBrandResolver"/>,
/// <see cref="HostSettingsValidator"/>, and <see cref="HostBrandState"/>, preserving existing logo, palette, and community links.
/// </summary>
public sealed class BrandSetupWizardAdapter : ISetupWizardBrandAdapter
{
    private readonly IServiceProvider _services;

    /// <summary>Initializes a new instance of the <see cref="BrandSetupWizardAdapter"/> class.</summary>
    /// <param name="services">The application service provider.</param>
    public BrandSetupWizardAdapter(IServiceProvider services)
    {
        this._services = services ?? throw new ArgumentNullException(nameof(services));
    }

    /// <inheritdoc />
    public async Task<SetupWizardBrandDraft> LoadAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await HostBrandResolver.LoadAsync(
            this._services.GetService<IHostSettingsService>(),
            this._services.GetService<IPersistenceContextProvider>(),
            this._services.GetService<HostBrandState>(),
            this._services.GetService<IHubFeatureGate>(),
            cancellationToken).ConfigureAwait(false);

        return ToDraft(snapshot);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SaveAsync(
        SetupWizardBrandDraft draft,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var candidate = new HostBrandSettings
        {
            Name = (draft.Name ?? string.Empty).Trim(),
            ShortDescription = (draft.ShortDescription ?? string.Empty).Trim(),
        };

        var errors = new List<string>();
        if (!HostSettingsValidator.ValidateServerName(candidate.Name, isVi, out _, out _, out var nameError, out var normalizedName))
        {
            errors.Add(nameError);
        }
        else
        {
            candidate.Name = normalizedName;
        }

        errors.AddRange(HostSettingsValidator.ValidateBrand(candidate, requireName: false, vi: isVi));
        if (errors.Count > 0)
        {
            return errors;
        }

        var featureGate = this._services.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        var hostSettings = this._services.GetService<IHostSettingsService>();
        var persistence = this._services.GetService<IPersistenceContextProvider>();
        var pluginOps = this._services.GetService<PluginWriteOperations>();
        var brandState = this._services.GetService<HostBrandState>();

        var current = await HostBrandResolver.LoadAsync(hostSettings, persistence, brandState, featureGate, cancellationToken).ConfigureAwait(false);
        var updatedBrand = current.Brand.Clone();
        updatedBrand.Name = candidate.Name;
        updatedBrand.ShortDescription = candidate.ShortDescription;

        var saved = await HostBrandResolver.SaveAsync(
            hostSettings,
            persistence,
            pluginOps,
            updatedBrand,
            pendingUploadedLogo: null,
            removeUploadedLogo: false,
            notifier: brandState,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        draft.Name = saved.Brand.Name;
        draft.ShortDescription = saved.Brand.ShortDescription;
        draft.HasUnifiedBrandAdapter = true;
        draft.HasLogo = !string.IsNullOrWhiteSpace(saved.AdminLogoUrl);
        draft.AdminLogoUrl = string.IsNullOrWhiteSpace(saved.AdminLogoUrl) ? null : saved.AdminLogoUrl;
        return [];
    }

    private static SetupWizardBrandDraft ToDraft(HostBrandSnapshot snapshot) => new()
    {
        Name = snapshot.Brand.Name,
        ShortDescription = snapshot.Brand.ShortDescription,
        HasUnifiedBrandAdapter = true,
        HasLogo = !string.IsNullOrWhiteSpace(snapshot.AdminLogoUrl),
        AdminLogoUrl = string.IsNullOrWhiteSpace(snapshot.AdminLogoUrl) ? null : snapshot.AdminLogoUrl,
    };
}
