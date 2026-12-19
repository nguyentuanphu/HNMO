// <copyright file="SeasonsPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Unified Admin Panel page for inspecting and enabling Season 6.3, Season 9, and Arena.
/// </summary>
public partial class SeasonsPage : IDisposable
{
    private sealed record RealmLiveStatus(string Season, string State, int? ElapsedSeconds, bool FirstStartNote, string? DownReason, string? LastError);

    private HostSettings? _settings;
    private IReadOnlyList<SeasonPanel> _panels = [];
    private Dictionary<string, RealmLiveStatus> _realmStatuses = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _errors = [];
    private string? _statusMessage;
    private bool _initialSeasonNine;
    private bool _initialArena;
    private bool _needsRestart;
    private bool _confirmRestart;
    private CancellationTokenSource? _pollCts;
    private HostHubLinkStatus _hubLinkStatus = new(false, null, null, [], null, "Not linked");

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = default!;

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = default!;

    [Inject]
    private IServerRestartService RestartService { get; set; } = default!;

    [Inject]
    private IHttpContextAccessor HttpContextAccessor { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    private bool IsHostComputer { get; set; }

    private bool SeasonNineDataAvailable { get; set; } = true;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this.IsHostComputer = HostComputerRequest.IsFromHostComputer(this.HttpContextAccessor.HttpContext);
        this.SeasonNineDataAvailable = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE") != "0";
        this._hubLinkStatus = this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus()
            ?? DeveloperHub.IsHostLinkedToHub();
        this._settings = this.SettingsService.Load();
        this._initialSeasonNine = this._settings.SeasonNineEnabled;
        this._initialArena = this._settings.ArenaEnabled;
        this.RefreshPanels();
        if (this.IsHostComputer)
        {
            await this.FetchRealmStatusesAsync().ConfigureAwait(true);
            this.EnsurePollingIfStarting();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._pollCts?.Cancel();
        this._pollCts?.Dispose();
    }


    private string FormatPorts(int connectPort, int adminPort) =>
        string.Format(CultureInfo.CurrentUICulture, Resources.SeasonsPortsSummary, connectPort, adminPort);

    private void RefreshPanels()
    {
        if (this._settings is null)
        {
            return;
        }

        this._panels = SeasonPanels.ForRequest(HnmoSeasonInstance.Current, this._settings, this.Navigation.BaseUri, this.Navigation.Uri);
    }

    private async Task SaveAsync()
    {
        if (!this.IsHostComputer || this._settings is null)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        if (this._settings.SeasonNineEnabled && !this.SeasonNineDataAvailable)
        {
            this._errors.Add(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                ? "Gói dữ liệu Season 9 (Data_S9) chưa có trong bản cài đặt này nên không thể bật Season 9."
                : "The Season 9 data pack (Data_S9) is not included in this installation, so Season 9 cannot be enabled.");
            return;
        }

        var bound = new HashSet<int>
        {
            this._settings.WebPort,
            this._settings.AdminPort,
            this._settings.ConnectServerPort,
            this._settings.DatabasePort,
        };
        var validationErrors = this.SettingsService.Validate(this._settings, bound);
        if (validationErrors.Count > 0)
        {
            this._errors.AddRange(validationErrors);
            return;
        }

        await this.SettingsService.SaveAsync(this._settings, newDatabasePassword: null).ConfigureAwait(false);
        var seasonsChanged = this._settings.SeasonNineEnabled != this._initialSeasonNine
            || this._settings.ArenaEnabled != this._initialArena;
        var syncedWithLauncher = false;
        if (seasonsChanged
            && int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            && launcherPort is >= 1 and <= 65535)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{launcherPort}/api/control/seasons/sync");
                if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
                {
                    req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
                }

                using var resp = await http.SendAsync(req).ConfigureAwait(false);
                syncedWithLauncher = resp.IsSuccessStatusCode;
            }
            catch
            {
                // Fall back to restart notice if launcher isn't reachable.
            }
        }

        if (syncedWithLauncher)
        {
            this._initialSeasonNine = this._settings.SeasonNineEnabled;
            this._initialArena = this._settings.ArenaEnabled;
        }

        this._needsRestart = seasonsChanged && !syncedWithLauncher;
        this._statusMessage = Resources.SeasonsSaved;
        this.RefreshPanels();
        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
        this.EnsurePollingIfStarting();
    }

    private async Task RestartRealmAsync(string season)
    {
        if (!this.IsHostComputer
            || !int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{launcherPort}/api/control/realms/{Uri.EscapeDataString(season)}/restart");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            string? opState = null;
            string? opId = null;
            string? opError = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    opState = doc.RootElement.TryGetProperty("state", out var st) ? st.GetString() : null;
                    opId = doc.RootElement.TryGetProperty("operationId", out var idEl) ? idEl.GetString() : null;
                    opError = doc.RootElement.TryGetProperty("error", out var errEl) ? errEl.GetString() : null;
                }
                catch (JsonException)
                {
                }
            }

            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
            if (!resp.IsSuccessStatusCode || string.Equals(opState, "failed", StringComparison.OrdinalIgnoreCase))
            {
                this._statusMessage = null;
                this._errors.Add(opError ?? (isVi ? $"Khởi động lại {season.ToUpperInvariant()} thất bại." : $"Failed restarting {season.ToUpperInvariant()}."));
            }
            else if (string.Equals(opState, "accepted", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(opId))
            {
                this._statusMessage = isVi
                    ? $"Đang khởi động lại {season.ToUpperInvariant()} (các realm khác vẫn chạy bình thường)."
                    : $"Restarting {season.ToUpperInvariant()} (other running realms stay up).";
                _ = this.PollRealmOperationAsync(launcherPort, season, opId, isVi);
            }
            else
            {
                this._statusMessage = isVi
                    ? $"Đã khởi động lại {season.ToUpperInvariant()}."
                    : $"{season.ToUpperInvariant()} restarted.";
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._errors.Add(ex.Message);
        }

        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
        this.EnsurePollingIfStarting();
    }

    private async Task PollRealmOperationAsync(int launcherPort, string season, string operationId, bool isVi)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var deadline = DateTimeOffset.UtcNow.AddMinutes(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(500).ConfigureAwait(false);
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{launcherPort}/api/control/operations/{Uri.EscapeDataString(operationId)}");
                if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
                {
                    req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
                }

                using var resp = await http.SendAsync(req).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    break;
                }

                await using var s = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(s).ConfigureAwait(false);
                var st = doc.RootElement.TryGetProperty("state", out var stEl) ? stEl.GetString() : null;
                if (string.Equals(st, "done", StringComparison.OrdinalIgnoreCase))
                {
                    await this.InvokeAsync(async () =>
                    {
                        this._statusMessage = isVi ? $"Đã khởi động lại {season.ToUpperInvariant()}." : $"{season.ToUpperInvariant()} restarted.";
                        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                        this.StateHasChanged();
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(st, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    var err = doc.RootElement.TryGetProperty("error", out var errEl) ? errEl.GetString() : null;
                    await this.InvokeAsync(async () =>
                    {
                        this._statusMessage = null;
                        this._errors.Add(err ?? (isVi ? $"Khởi động lại {season.ToUpperInvariant()} thất bại." : $"Failed restarting {season.ToUpperInvariant()}."));
                        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                        this.StateHasChanged();
                    }).ConfigureAwait(false);
                    return;
                }
            }
        }
        catch
        {
        }
    }

    private async Task FetchRealmStatusesAsync()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{launcherPort}/api/control/status");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("realmStatuses", out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var updated = new Dictionary<string, RealmLiveStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in arr.EnumerateArray())
            {
                var season = item.TryGetProperty("season", out var sEl) ? sEl.GetString() : null;
                var state = item.TryGetProperty("state", out var stEl) ? stEl.GetString() : null;
                if (string.IsNullOrEmpty(season) || string.IsNullOrEmpty(state))
                {
                    continue;
                }

                int? elapsed = item.TryGetProperty("elapsedSeconds", out var eEl) && eEl.ValueKind == JsonValueKind.Number ? eEl.GetInt32() : null;
                var firstStart = item.TryGetProperty("firstStartNote", out var fEl) && fEl.ValueKind == JsonValueKind.True;
                var downReason = item.TryGetProperty("downReason", out var dEl) && dEl.ValueKind == JsonValueKind.String ? dEl.GetString() : null;
                var lastError = item.TryGetProperty("lastError", out var lEl) && lEl.ValueKind == JsonValueKind.String ? lEl.GetString() : null;
                updated[season] = new RealmLiveStatus(season, state, elapsed, firstStart, downReason, lastError);
            }

            this._realmStatuses = updated;
        }
        catch
        {
        }
    }

    private void EnsurePollingIfStarting()
    {
        var anyStarting = this._realmStatuses.Values.Any(r => r.State is "starting" or "restarting");
        if (!anyStarting)
        {
            this._pollCts?.Cancel();
            this._pollCts?.Dispose();
            this._pollCts = null;
            return;
        }

        if (this._pollCts is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        this._pollCts = cts;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    await this.FetchRealmStatusesAsync().ConfigureAwait(false);
                    await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
                    if (!this._realmStatuses.Values.Any(r => r.State is "starting" or "restarting"))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private string FormatRealmState(string season, string fallback)
    {
        if (!this._realmStatuses.TryGetValue(season, out var live))
        {
            return fallback;
        }

        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
        var label = live.State switch
        {
            "starting" => isVi ? "Đang khởi động" : "Starting",
            "ready" => isVi ? "Sẵn sàng" : "Ready",
            "stopped" => isVi ? "Đã dừng" : "Stopped",
            "restarting" => isVi ? "Đang khởi động lại" : "Restarting",
            "failed" => isVi ? "Thất bại" : "Failed",
            "off" => isVi ? "Đang tắt" : "Off",
            _ => live.State,
        };
        if (live.State is "starting" or "restarting" && live.ElapsedSeconds is { } sec)
        {
            return $"{label} ({sec}s)";
        }

        return label;
    }

    private string RealmBadgeClass(string season, string fallbackClass)
    {
        if (!this._realmStatuses.TryGetValue(season, out var live))
        {
            return fallbackClass;
        }

        return live.State switch
        {
            "ready" => "text-bg-success",
            "starting" or "restarting" => "text-bg-warning",
            "stopped" or "failed" => "text-bg-danger",
            _ => "text-bg-secondary",
        };
    }

    private async Task RestartAsync()
    {
        if (!this.IsHostComputer)
        {
            return;
        }

        this._confirmRestart = false;
        this._statusMessage = Resources.SeasonsRestartSent;
        await this.RestartService.RequestRestartAsync().ConfigureAwait(false);
    }

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
