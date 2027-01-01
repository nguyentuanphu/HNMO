// <copyright file="LiveReloadToastHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Web.Shared.Components.Toast;

/// <summary>
/// Deterministic hot-reload domains applied to running GameServer RAM in &lt; 1s with zero player disconnect.
/// </summary>
public enum LiveReloadDomain : byte
{
    /// <summary>NPC merchant item lists, prices, durability, and +0..+15 presets.</summary>
    MerchantShops = 1,

    /// <summary>Active Cash Shop catalog, banners, and WCoin/GP pricing.</summary>
    CashShop = 2,

    /// <summary>EXP, Master EXP, Zen/item drop rates, and IsActive guards.</summary>
    RatesAndDrops = 3,

    /// <summary>Chaos Machine mix success % and Jewel upgrade rates.</summary>
    ChaosAndJewels = 4,

    /// <summary>Bot counts, presets, Anti-KS radius/curve, and AutoPlay policy.</summary>
    BotsAndAutoPlay = 5,

    /// <summary>Reset requirements/rewards/limits and starter kit items.</summary>
    ResetAndStarter = 6,

    /// <summary>Event schedules, boss respawns, and reward tables.</summary>
    EventsAndRewards = 7,

    /// <summary>Server name, MOTD, announcements, banners, and community links.</summary>
    NoticesAndBranding = 8,

    /// <summary>PK clear cost, safezone/PvP flags, and anti-cheat thresholds.</summary>
    PvpAndSecurity = 9,
}

/// <summary>
/// Domains that strictly require a controlled season restart before taking effect.
/// </summary>
public enum RestartRequiredDomain : byte
{
    /// <summary>Spawning or tearing down a season realm process and ConnectServer slot.</summary>
    SeasonEnableDisable = 1,

    /// <summary>Rebinding TCP/UDP listeners, connection strings, or database pool settings.</summary>
    NetworkPortsOrDatabase = 2,

    /// <summary>Reloading static terrain/map grids or applying binary/schema upgrades.</summary>
    MapTerrainOrUpgrade = 3,

    /// <summary>General server, Discord, logging, or game configuration settings.</summary>
    Settings = 4,
}

/// <summary>
/// Outcome of a live configuration reload attempt.
/// </summary>
/// <param name="Succeeded">Whether the atomic in-memory snapshot swap succeeded.</param>
/// <param name="Domain">The target hot-reload domain.</param>
/// <param name="AppliedRevision">Monotonic revision applied.</param>
/// <param name="ElapsedMs">Elapsed reload duration in milliseconds.</param>
/// <param name="ErrorCode">Optional machine-readable error code.</param>
/// <param name="ErrorMessageEn">Optional English error message.</param>
/// <param name="ErrorMessageVi">Optional Vietnamese error message.</param>
public sealed record LiveReloadResult(
    bool Succeeded,
    LiveReloadDomain Domain,
    long AppliedRevision,
    int ElapsedMs,
    string? ErrorCode = null,
    string? ErrorMessageEn = null,
    string? ErrorMessageVi = null);

/// <summary>
/// Tracks pending restart-required domains per realm and coordinates 1-click 10s countdown restarts.
/// </summary>
public interface IPendingRestartCoordinator
{
    /// <summary>Raised when pending restart domains change.</summary>
    event EventHandler? Changed;

    /// <summary>Returns the deduplicated pending restart-required domains for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <returns>Ordered pending domains.</returns>
    IReadOnlyCollection<RestartRequiredDomain> GetPendingDomains(string realmKey);

    /// <summary>Records a saved change that requires a season restart.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="domain">The restart-required domain.</param>
    void MarkRestartRequired(string realmKey, RestartRequiredDomain domain);

    /// <summary>Clears pending restart flags for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Target realm key.</param>
    void ClearPendingRestarts(string realmKey);

    /// <summary>Clears specific pending restart domains for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="domains">Domains that have been reloaded or restarted.</param>
    void ClearPendingRestartDomains(string realmKey, params RestartRequiredDomain[] domains);

    /// <summary>Triggers a 10-second in-game countdown and graceful restart for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="isAdministrator">Whether the caller holds the Administrator policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tuple indicating success and optional localized error.</returns>
    Task<(bool Succeeded, string? ErrorMessage)> TriggerCountdownRestartAsync(
        string realmKey,
        bool isAdministrator,
        CancellationToken cancellationToken = default);

    /// <summary>Cancels an active 10-second restart countdown for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="isAdministrator">Whether the caller holds the Administrator policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if canceled; otherwise <c>false</c>.</returns>
    Task<bool> CancelCountdownRestartAsync(
        string realmKey,
        bool isAdministrator,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default thread-safe coordinator for pending restart domains and countdown restart requests.
/// </summary>
public sealed class PendingRestartCoordinator : IPendingRestartCoordinator
{
    private readonly ConcurrentDictionary<string, HashSet<RestartRequiredDomain>> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, CancellationToken, Task<bool>>? _restartHandler;
    private readonly Func<string, CancellationToken, Task<bool>>? _cancelHandler;

    /// <summary>
    /// Initializes a new instance of the <see cref="PendingRestartCoordinator"/> class.
    /// </summary>
    /// <param name="restartHandler">Optional restart callback (defaults to clearing pending state on success).</param>
    /// <param name="cancelHandler">Optional cancel callback.</param>
    public PendingRestartCoordinator(
        Func<string, CancellationToken, Task<bool>>? restartHandler = null,
        Func<string, CancellationToken, Task<bool>>? cancelHandler = null)
    {
        this._restartHandler = restartHandler;
        this._cancelHandler = cancelHandler;
    }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public IReadOnlyCollection<RestartRequiredDomain> GetPendingDomains(string realmKey)
    {
        var key = NormalizeRealm(realmKey);
        if (!this._pending.TryGetValue(key, out var set))
        {
            return [];
        }

        lock (set)
        {
            return set.OrderBy(d => (byte)d).ToArray();
        }
    }

    /// <inheritdoc />
    public void MarkRestartRequired(string realmKey, RestartRequiredDomain domain)
    {
        var key = NormalizeRealm(realmKey);
        var set = this._pending.GetOrAdd(key, _ => new HashSet<RestartRequiredDomain>());
        bool added;
        lock (set)
        {
            added = set.Add(domain);
        }

        if (added)
        {
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public void ClearPendingRestarts(string realmKey)
    {
        var key = NormalizeRealm(realmKey);
        if (this._pending.TryRemove(key, out var removed))
        {
            lock (removed)
            {
                removed.Clear();
            }

            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public void ClearPendingRestartDomains(string realmKey, params RestartRequiredDomain[] domains)
    {
        if (domains.Length == 0)
        {
            return;
        }

        var key = NormalizeRealm(realmKey);
        if (!this._pending.TryGetValue(key, out var set))
        {
            return;
        }

        var changed = false;
        lock (set)
        {
            foreach (var domain in domains)
            {
                if (set.Remove(domain))
                {
                    changed = true;
                }
            }
        }

        if (changed)
        {
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<(bool Succeeded, string? ErrorMessage)> TriggerCountdownRestartAsync(
        string realmKey,
        bool isAdministrator,
        CancellationToken cancellationToken = default)
    {
        if (!isAdministrator)
        {
            return (false, "Administrator permission is required to restart a season.");
        }

        var key = NormalizeRealm(realmKey);
        var ok = this._restartHandler is not null
            ? await this._restartHandler(key, cancellationToken).ConfigureAwait(false)
            : true;
        if (ok)
        {
            this.ClearPendingRestarts(key);
            return (true, null);
        }

        return (false, "Could not start the 10-second season restart countdown.");
    }

    /// <inheritdoc />
    public async Task<bool> CancelCountdownRestartAsync(
        string realmKey,
        bool isAdministrator,
        CancellationToken cancellationToken = default)
    {
        if (!isAdministrator)
        {
            return false;
        }

        var key = NormalizeRealm(realmKey);
        return this._cancelHandler is not null
            ? await this._cancelHandler(key, cancellationToken).ConfigureAwait(false)
            : true;
    }

    private static string NormalizeRealm(string? realmKey)
        => string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();
}

/// <summary>
/// Emits standardized EN/VI <see cref="IToastService"/> feedback for <see cref="LiveReloadResult"/>.
/// </summary>
public static class LiveReloadToastHelper
{
    /// <summary>Shows a green EN/VI success toast or fail-closed error toast for a live reload result.</summary>
    /// <param name="toastService">The toast service.</param>
    /// <param name="result">The live reload result.</param>
    /// <param name="culture">Optional UI culture override.</param>
    public static void ShowResultToast(
        IToastService? toastService,
        LiveReloadResult result,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (toastService is null)
        {
            return;
        }

        var ui = culture ?? CultureInfo.CurrentUICulture;
        var isVi = string.Equals(ui.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

        if (result.Succeeded)
        {
            var msg = isVi
                ? $"Đã lưu và áp dụng ngay — không cần khởi động lại ({result.ElapsedMs} ms)"
                : $"Saved & applied live — no restart needed ({result.ElapsedMs} ms)";
            toastService.ShowSuccess(msg);
        }
        else
        {
            var msg = isVi
                ? (result.ErrorMessageVi ?? "Đã lưu, nhưng áp dụng trực tiếp thất bại — cấu hình cũ vẫn đang chạy.")
                : (result.ErrorMessageEn ?? "Saved, but live apply failed — previous settings remain active.");
            toastService.ShowError(msg);
        }
    }
}
