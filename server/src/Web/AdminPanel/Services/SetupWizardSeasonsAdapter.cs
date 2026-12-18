// <copyright file="SetupWizardSeasonsAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Concrete <see cref="ISetupWizardSeasonsAdapter"/> enforcing 1.0.8 single-season unlinked vs. Hub-linked
/// all-4-season policy via <see cref="ISeasonAdmissionService"/> and persisting <see cref="HostSettings"/>
/// via <see cref="IHostSettingsService"/>.
/// </summary>
public sealed class SetupWizardSeasonsAdapter : ISetupWizardSeasonsAdapter
{
    private readonly IHostSettingsService _settingsService;
    private readonly ISeasonAdmissionService _admissionService;
    private readonly ILogger<SetupWizardSeasonsAdapter> _logger;

    /// <summary>Initializes a new instance of the <see cref="SetupWizardSeasonsAdapter"/> class.</summary>
    /// <param name="settingsService">The host settings service.</param>
    /// <param name="admissionService">The authoritative season admission policy service.</param>
    /// <param name="logger">Optional logger.</param>
    public SetupWizardSeasonsAdapter(
        IHostSettingsService settingsService,
        ISeasonAdmissionService admissionService,
        ILogger<SetupWizardSeasonsAdapter>? logger = null)
    {
        this._settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        this._admissionService = admissionService ?? throw new ArgumentNullException(nameof(admissionService));
        this._logger = logger ?? NullLogger<SetupWizardSeasonsAdapter>.Instance;
    }

    /// <inheritdoc />
    public Task<SetupWizardSeasonsDraft> LoadAsync(
        SetupWizardChecklistState checklist,
        SetupWizardHubLinkStatus hubLink,
        bool isHostComputer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checklist);
        ArgumentNullException.ThrowIfNull(hubLink);

        var linkStatus = this._admissionService.GetLinkStatus();
        var draft = new SetupWizardSeasonsDraft
        {
            IsHostComputer = isHostComputer,
            HubLinked = linkStatus.IsLinked || hubLink.IsLinked,
            SeasonNineDataAvailable = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE") != "0",
            SupportsSeasonSixToggle = true,
            SeasonSixEnabled = true,
            ClassicEnabled = checklist.ClassicSelected,
        };

        try
        {
            var host = this._settingsService.Load();
            draft.SeasonSixEnabled = host.SeasonSixEnabled;
            draft.SeasonNineEnabled = host.SeasonNineEnabled;
            draft.ArenaEnabled = host.ArenaEnabled;
            draft.ClassicEnabled = host.ClassicEnabled;
            draft.GrandfatheredMultiSeason = host.GrandfatheredMultiSeason;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            this._logger.LogWarning(ex, "Couldn't load HostSettings for SetupWizardSeasonsAdapter.");
        }

        return Task.FromResult(draft);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SaveAsync(
        SetupWizardSeasonsDraft draft,
        SetupWizardChecklistState checklist,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(checklist);

        if (draft.SeasonNineEnabled && !draft.SeasonNineDataAvailable)
        {
            return
            [
                isVi
                    ? "Gói dữ liệu Season 9 (Data_S9) chưa có trong bản cài đặt này nên không thể bật Season 9."
                    : "The Season 9 data pack (Data_S9) is not included in this installation, so Season 9 cannot be enabled.",
            ];
        }

        var settings = this._settingsService.Load();
        var currentSnapshot = new HostSettings
        {
            SeasonSixEnabled = settings.SeasonSixEnabled,
            SeasonNineEnabled = settings.SeasonNineEnabled,
            ArenaEnabled = settings.ArenaEnabled,
            ClassicEnabled = settings.ClassicEnabled,
            GrandfatheredMultiSeason = settings.GrandfatheredMultiSeason,
        };

        settings.SeasonSixEnabled = draft.SeasonSixEnabled;
        settings.SeasonNineEnabled = draft.SeasonNineEnabled;
        settings.ArenaEnabled = draft.ArenaEnabled;
        settings.ClassicEnabled = draft.ClassicEnabled;

        var admission = this._admissionService.EvaluateSave(settings, currentSnapshot);
        if (!admission.Allowed)
        {
            // Roll back mutated flags when the injected settings store returns a shared instance.
            settings.SeasonSixEnabled = currentSnapshot.SeasonSixEnabled;
            settings.SeasonNineEnabled = currentSnapshot.SeasonNineEnabled;
            settings.ArenaEnabled = currentSnapshot.ArenaEnabled;
            settings.ClassicEnabled = currentSnapshot.ClassicEnabled;
            return [isVi ? admission.ReasonVi : admission.ReasonEn];
        }

        var bound = new HashSet<int>
        {
            settings.WebPort,
            settings.AdminPort,
            settings.ConnectServerPort,
            settings.DatabasePort,
        };
        var hostErrors = this._settingsService.Validate(settings, bound);
        if (hostErrors.Count > 0)
        {
            settings.SeasonSixEnabled = currentSnapshot.SeasonSixEnabled;
            settings.SeasonNineEnabled = currentSnapshot.SeasonNineEnabled;
            settings.ArenaEnabled = currentSnapshot.ArenaEnabled;
            settings.ClassicEnabled = currentSnapshot.ClassicEnabled;
            return hostErrors;
        }

        await this._settingsService.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
        await TrySyncLauncherSeasonsAsync(cancellationToken).ConfigureAwait(false);
        checklist.ClassicSelected = draft.ClassicEnabled;
        return [];
    }

    private static async Task TrySyncLauncherSeasonsAsync(CancellationToken cancellationToken)
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var req = new HttpRequestMessage(
                HttpMethod.Post,
                $"{Uri.UriSchemeHttp}://127.0.0.1:{launcherPort}/api/control/seasons/sync");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            _ = resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Launcher may not be running in isolated tests.
        }
    }
}
