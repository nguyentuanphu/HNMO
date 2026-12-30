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
                    ? "Gói dữ liệu Season 9 (Data/packs/s9) chưa có trong bản cài đặt này nên không thể bật Season 9."
                    : "The Season 9 data pack (Data/packs/s9) is not included in this installation, so Season 9 cannot be enabled.",
            ];
        }

        var settings = this._settingsService.Load();
        var currentSnapshot = settings.CloneAdmissionSnapshot();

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

        var bound = SetupWizardService.BuildAlreadyBoundPorts(settings);
        var hostErrors = this._settingsService.Validate(settings, bound);
        if (hostErrors.Count > 0)
        {
            settings.SeasonSixEnabled = currentSnapshot.SeasonSixEnabled;
            settings.SeasonNineEnabled = currentSnapshot.SeasonNineEnabled;
            settings.ArenaEnabled = currentSnapshot.ArenaEnabled;
            settings.ClassicEnabled = currentSnapshot.ClassicEnabled;
            return SetupWizardService.EnrichStep1HostValidationErrors(hostErrors, isVi);
        }

        await this._settingsService.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
        await TrySyncLauncherSeasonsAsync(cancellationToken).ConfigureAwait(false);
        RealmPanelStates.NotifyChanged();
        checklist.ClassicSelected = draft.ClassicEnabled;
        return [];
    }

    /// <summary>Gets whether <paramref name="seasonKey"/> selects Classic 0.97d.</summary>
    /// <param name="seasonKey">The season key.</param>
    /// <returns><see langword="true"/> when <paramref name="seasonKey"/> is <c>classic</c>; otherwise <see langword="false"/>.</returns>
    public static bool IsClassicSeason(string? seasonKey) =>
        string.Equals(seasonKey?.Trim(), HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves the effective AutoPlay policy for <paramref name="seasonKey"/>.
    /// Classic 0.97d enforces <c>AutoPlay = false</c> (<c>AutoPlayLockedOff = true</c>),
    /// whereas <c>s6</c>, <c>s9</c>, and <c>arena</c> allow AutoPlay to be toggled.
    /// </summary>
    /// <param name="seasonKey">The selected season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="requestedAutoPlay">Whether AutoPlay was requested.</param>
    /// <returns>The resolved <see cref="SeasonAutoPlayPolicy"/>.</returns>
    public static SeasonAutoPlayPolicy ResolveAutoPlayPolicy(string? seasonKey, bool requestedAutoPlay)
    {
        var canonical = HnmoSeasonInstance.TryParse(seasonKey, out var parsed)
            ? parsed
            : HnmoSeasonInstance.SeasonSix;

        if (string.Equals(canonical, HnmoSeasonInstance.Classic, StringComparison.Ordinal))
        {
            return new SeasonAutoPlayPolicy(
                SeasonKey: HnmoSeasonInstance.Classic,
                AutoPlayEnabled: false,
                AutoPlayLockedOff: true,
                LockReasonEn: "Classic 0.97d locks AutoPlay OFF to preserve authentic manual gameplay.",
                LockReasonVi: "Classic 0.97d khóa AutoPlay TẮT để giữ nguyên lối chơi thủ công cổ điển.");
        }

        return new SeasonAutoPlayPolicy(
            SeasonKey: canonical,
            AutoPlayEnabled: requestedAutoPlay,
            AutoPlayLockedOff: false);
    }

    /// <summary>
    /// Validates an AutoPlay toggle request for <paramref name="seasonKey"/>,
    /// rejecting attempts to enable AutoPlay when Classic 0.97d is selected.
    /// </summary>
    /// <param name="seasonKey">The selected season key.</param>
    /// <param name="requestedAutoPlay">Whether AutoPlay was requested.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors, or empty when allowed.</returns>
    public static IReadOnlyList<string> ValidateAutoPlaySelection(string? seasonKey, bool requestedAutoPlay, bool isVi)
    {
        if (IsClassicSeason(seasonKey) && requestedAutoPlay)
        {
            return
            [
                isVi
                    ? "Classic 0.97d không cho phép bật AutoPlay (AutoPlay bị khóa TẮT)."
                    : "Classic 0.97d does not allow enabling AutoPlay (AutoPlay is locked OFF).",
            ];
        }

        return [];
    }

    /// <summary>
    /// Validates AutoPlay policy for <paramref name="defaultSeason"/> and saves active seasons when valid.
    /// </summary>
    /// <param name="draft">The seasons draft.</param>
    /// <param name="checklist">The persisted checklist state.</param>
    /// <param name="defaultSeason">The selected default season key.</param>
    /// <param name="requestedAutoPlay">Whether AutoPlay was requested.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The save result containing any validation errors and the resolved AutoPlay policy.</returns>
    public async Task<SeasonSaveWithAutoPlayResult> SaveWithAutoPlayAsync(
        SetupWizardSeasonsDraft draft,
        SetupWizardChecklistState checklist,
        string? defaultSeason,
        bool requestedAutoPlay,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(checklist);

        var effectiveSeason = ResolveEffectiveSeasonKey(draft, defaultSeason);
        var autoPlayErrors = ValidateAutoPlaySelection(effectiveSeason, requestedAutoPlay, isVi);
        var policy = ResolveAutoPlayPolicy(effectiveSeason, requestedAutoPlay);
        if (autoPlayErrors.Count > 0)
        {
            return new SeasonSaveWithAutoPlayResult(autoPlayErrors, policy);
        }

        var errors = await this.SaveAsync(draft, checklist, isVi, cancellationToken).ConfigureAwait(false);
        return new SeasonSaveWithAutoPlayResult(errors, policy);
    }

    private static string ResolveEffectiveSeasonKey(SetupWizardSeasonsDraft draft, string? defaultSeason)
    {
        if (HnmoSeasonInstance.TryParse(defaultSeason, out var parsed))
        {
            return parsed;
        }

        if (draft.ClassicEnabled && !draft.SeasonSixEnabled && !draft.SeasonNineEnabled)
        {
            return HnmoSeasonInstance.Classic;
        }

        if (draft.SeasonNineEnabled && !draft.SeasonSixEnabled)
        {
            return HnmoSeasonInstance.SeasonNine;
        }

        if (draft.ArenaEnabled && !draft.SeasonSixEnabled && !draft.SeasonNineEnabled && !draft.ClassicEnabled)
        {
            return HnmoSeasonInstance.Arena;
        }

        return HnmoSeasonInstance.SeasonSix;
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

/// <summary>Resolved AutoPlay policy for a selected season.</summary>
/// <param name="SeasonKey">Canonical season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="AutoPlayEnabled">Effective AutoPlay enabled flag.</param>
/// <param name="AutoPlayLockedOff">Whether AutoPlay is locked OFF by the season policy (true for <c>classic</c>).</param>
/// <param name="LockReasonEn">Optional English explanation when locked.</param>
/// <param name="LockReasonVi">Optional Vietnamese explanation when locked.</param>
public sealed record SeasonAutoPlayPolicy(
    string SeasonKey,
    bool AutoPlayEnabled,
    bool AutoPlayLockedOff,
    string? LockReasonEn = null,
    string? LockReasonVi = null);

/// <summary>Result of validating AutoPlay policy and saving active seasons.</summary>
/// <param name="Errors">Validation errors, or empty when saved.</param>
/// <param name="AutoPlayPolicy">Resolved AutoPlay policy for the selected season.</param>
public sealed record SeasonSaveWithAutoPlayResult(
    IReadOnlyList<string> Errors,
    SeasonAutoPlayPolicy AutoPlayPolicy);
