// <copyright file="LicencePickupService.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Security.Cryptography;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Picks up a bought licence: while one is awaited, the main program asks the hub on the backoff of
/// <see cref="DeveloperHub.PurchaseBackoff"/> (about 8 calls in 30 minutes; this loop ticks every 20 seconds and asks
/// only when a step is due). Every program (Season 9 and the Arena too) puts a changed licence file to use without a
/// restart; that check reads the file silently.
/// </summary>
internal sealed class LicencePickupService : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(20);

    private readonly IHostLicenseProvider _licences;
    private readonly ILogger<LicencePickupService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string?, LicenceFileState> _readState;
    private readonly Func<string?> _resolveConfiguredPath;
    private readonly Func<bool> _isPrimaryHub;
    private LicenceFileState? _seenState;
    private bool _isMissing;

    /// <summary>Initializes a new instance of the <see cref="LicencePickupService"/> class.</summary>
    /// <param name="licences">The licence provider.</param>
    /// <param name="logger">The logger.</param>
    public LicencePickupService(IHostLicenseProvider licences, ILogger<LicencePickupService> logger)
        : this(licences, logger, TimeProvider.System, ReadStateOfFolder, ResolveDefaultConfiguredPath)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LicencePickupService"/> class for tests.</summary>
    /// <param name="licences">The licence provider.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="readState">Reads the state of the folder's licence, given the configured path of an earlier version's file.</param>
    /// <param name="resolveConfiguredPath">Resolves the configured licence file path, if any.</param>
    /// <param name="isPrimaryHub">Optional override determining whether this instance owns folder-wide hub tasks.</param>
    internal LicencePickupService(
        IHostLicenseProvider licences,
        ILogger<LicencePickupService> logger,
        TimeProvider timeProvider,
        Func<string?, LicenceFileState> readState,
        Func<string?>? resolveConfiguredPath = null,
        Func<bool>? isPrimaryHub = null)
    {
        this._licences = licences;
        this._logger = logger;
        this._timeProvider = timeProvider;
        this._readState = readState;
        this._resolveConfiguredPath = resolveConfiguredPath ?? (() => null);
        this._isPrimaryHub = isPrimaryHub ?? (() => HnmoSeasonInstance.IsPrimaryHubInstance(
            HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))));
    }

    /// <summary>One round: the hub when a licence is awaited (main program), then a changed licence file.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The task.</returns>
    internal async Task RunOnceAsync(DateTime nowUtc)
    {
        var installedByHub = false;
        if (this._isPrimaryHub() && DeveloperHub.Url.Length > 0 && DeveloperHub.ReadState().Purchase is not null)
        {
            var licence = await DeveloperHub.PollPurchaseAsync(nowUtc).ConfigureAwait(false);
            if (licence is not null)
            {
                if (HubLicenceInstaller.Install(licence, this._licences, this._logger) is not null)
                {
                    // Waiting ends only once the licence is installed; a failed install is tried again.
                    DeveloperHub.CompletePurchase();
                    installedByHub = true;
                }
            }
        }

        // Something changed on the hub for this server: the two questions below are due then.
        if (this._isPrimaryHub() && DeveloperHub.Url.Length > 0 && DeveloperHub.IsHostMarkCheckDue(nowUtc))
        {
            await DeveloperHub.CheckHostMarkAsync(nowUtc).ConfigureAwait(false);
        }

        // A plan given or changed on the hub is in use without a press by the host.
        if (this._isPrimaryHub() && DeveloperHub.Url.Length > 0
            && (DeveloperHub.IsGivenLicenceCheckDue(nowUtc) || DeveloperHub.IsSignInRenewalDue(nowUtc))
            && await DeveloperHub.FetchGivenLicenceAsync(nowUtc).ConfigureAwait(false) is { Licence: { } given }
            && HubLicenceInstaller.Install(given, this._licences, this._logger, keepBetter: true) is not null)
        {
            installedByHub = true;
        }

        // After the licence, whose answer brings the switches of the hub too.
        if (this._isPrimaryHub() && DeveloperHub.Url.Length > 0 && DeveloperHub.IsHostPolicyCheckDue(nowUtc))
        {
            await DeveloperHub.FetchHostPolicyAsync(nowUtc).ConfigureAwait(false);
        }

        var configuredPath = this._resolveConfiguredPath();
        var current = this._readState(configuredPath);
        if (this._seenState is null || installedByHub)
        {
            // Startup (or HubLicenceInstaller just above) already applied the initial/installed file.
            this._seenState = current;
            this._isMissing = current.Kind == LicenceFileKind.Missing;
            return;
        }

        var isStillMissing = current.Kind != LicenceFileKind.Missing || this._isMissing;
        this._isMissing = current.Kind == LicenceFileKind.Missing;
        if (!isStillMissing)
        {
            // A file that is being replaced is gone for a moment: only one missing twice in a row was taken away.
            return;
        }

        if (!Equals(current, this._seenState))
        {
            this._licences.Apply(configuredPath);
            this._seenState = current;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await this.RunOnceAsync(this._timeProvider.GetUtcNow().UtcDateTime).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
                {
                    this._logger.LogDebug(ex, "HNMO licence: the licence couldn't be checked this round.");
                }

                await Task.Delay(Tick, this._timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    private static string? ResolveDefaultConfiguredPath() =>
        HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.LicenseFilePath;

    private static LicenceFileState ReadStateOfFolder(string? configuredPath)
    {
        var licence = FolderLicence.Read(FolderLicence.OldFiles(AppContext.BaseDirectory, configuredPath), out var isUnreadable, TimeSpan.Zero);
        return licence is not null ? LicenceFileState.Present(FolderLicenceFiles.HashOf(licence))
            : isUnreadable ? LicenceFileState.ReadError()
            : LicenceFileState.Missing();
    }

    internal readonly record struct LicenceFileState(LicenceFileKind Kind, string? ContentHash)
    {
        public static LicenceFileState Missing() => new(LicenceFileKind.Missing, null);

        public static LicenceFileState Present(string hash) => new(LicenceFileKind.Present, hash);

        public static LicenceFileState ReadError() => new(LicenceFileKind.ReadError, null);
    }

    internal enum LicenceFileKind
    {
        Missing,
        Present,
        ReadError,
    }
}
