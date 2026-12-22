// <copyright file="HostLoginRenewalService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// The host sign-in renewal inside a realm's program: it opens a game which waited for the host's sign-in, reminds the
/// game masters, tells the players why new accounts and characters wait, and asks the Hub for the current setting when a
/// step may be near. It never closes a game and never disconnects anybody.
/// </summary>
internal sealed class HostLoginRenewalService(IServiceProvider services, IServerProvider servers, ILogger<HostLoginRenewalService> logger) : BackgroundService
{
    /// <summary>How often a game master is reminded.</summary>
    internal static readonly TimeSpan RemindEvery = TimeSpan.FromHours(6);

    /// <summary>How often a player is told while restricted.</summary>
    internal static readonly TimeSpan TellPlayersEvery = TimeSpan.FromDays(1);

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);
    private readonly Dictionary<string, long> _told = new(StringComparer.OrdinalIgnoreCase);
    private long? _lastRefresh;

    /// <summary>
    /// Decides whether to ask the Hub for the current setting: at most once a day, and only when a step may be near or
    /// this computer's clock is behind the Hub's; every hour while the game waits.
    /// </summary>
    /// <param name="status">The renewal's state.</param>
    /// <param name="signedUtc">The time the Hub signed the stored setting.</param>
    /// <param name="nowUtc">This computer's time, used only as an estimate.</param>
    /// <param name="sinceLast">The time since the last question; none: not asked yet.</param>
    /// <param name="waiting">Whether the game waits for the host's sign-in.</param>
    /// <returns><see langword="true"/> to ask now.</returns>
    internal static bool IsRefreshDue(HostLoginStatus status, DateTimeOffset? signedUtc, DateTimeOffset nowUtc, TimeSpan? sinceLast, bool waiting)
    {
        if (waiting)
        {
            return sinceLast is null || sinceLast >= TimeSpan.FromHours(1);
        }

        if (!status.Applies || signedUtc is not { } signed || sinceLast < TimeSpan.FromDays(1))
        {
            return false;
        }

        var age = nowUtc - signed;
        return age < -TimeSpan.FromMinutes(5)
            || (age >= TimeSpan.FromDays(1) && status.DaysUsed + age.TotalDays >= status.Days.Early);
    }

    /// <summary>Gets what a player in the game is told now, if anything.</summary>
    /// <param name="status">The renewal's state.</param>
    /// <param name="isGameMaster">Whether the player is a game master.</param>
    /// <returns>The texts, or <see langword="null"/>.</returns>
    internal static (string En, string Vi)? NoticeFor(HostLoginStatus status, bool isGameMaster)
    {
        if (isGameMaster && status.State >= HostLoginState.Reminder)
        {
            return HostLoginMessages.ForGameMaster(status);
        }

        return status.IsRestricted ? (HostLoginMessages.PlayerEn, HostLoginMessages.PlayerVi) : null;
    }

    /// <summary>One step.</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>A task.</returns>
    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var status = DeveloperHub.HostLogin();
        var waiting = HostLoginStartGate.IsWaiting;
        var sinceLast = this._lastRefresh is { } last ? TimeSpan.FromMilliseconds(Environment.TickCount64 - last) : (TimeSpan?)null;
        if (DeveloperHub.Url.Length > 0
            && IsRefreshDue(status, HostLoginRenewalStore.ReadSignedTime(Path.GetDirectoryName(DeveloperHub.StateFile)), DateTimeOffset.UtcNow, sinceLast, waiting)
            && (waiting || IsPrimary()))
        {
            this._lastRefresh = Environment.TickCount64;
            await DeveloperHub.CheckForUpdateAsync(PackageBuildInfo.Running.BuildStamp ?? string.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            status = DeveloperHub.HostLogin();
        }

        if (HostLoginStartGate.TryOpen(status))
        {
            await this.OpenGameAsync().ConfigureAwait(false);
        }

        await this.TellAsync(status).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (HostLoginStartGate.IsWaiting)
        {
            logger.LogWarning("{En} / {Vi}", SeasonAdmissionRules.HostLoginRequiredMessageEn, SeasonAdmissionRules.HostLoginRequiredMessageVi);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(HostLoginStartGate.IsWaiting ? TimeSpan.FromSeconds(5) : Every, stoppingToken).ConfigureAwait(false);
                await this.RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Host sign-in renewal: a step failed; it is tried again.");
            }
        }
    }

    private static bool IsPrimary()
        => HnmoSeasonInstance.IsPrimaryHubInstance(HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)));

    private async Task OpenGameAsync()
    {
        logger.LogInformation("The host signed in: opening the game. / Chủ server đã đăng nhập: đang mở game.");
        try
        {
            await services.GetRequiredService<GameServerContainer>().RestartAllAsync(false).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!servers.Servers.OfType<IGameServerContextProvider>().Any())
            {
                HostLoginStartGate.Retry();
                logger.LogError(ex, "The game could not be opened after the host's sign-in; it is tried again.");
                return;
            }

            // Some game servers may be open with players on them: like at a normal start, the others stay with the host.
            logger.LogError(ex, "Not every game server could be opened after the host's sign-in; start it in the admin panel.");
        }

        try
        {
            if (services.GetServices<IHostedService>().OfType<ChatServerContainer>().FirstOrDefault() is { } chat)
            {
                await chat.RestartAllAsync(false).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The chat server could not be opened after the host's sign-in.");
        }
    }

    private async Task TellAsync(HostLoginStatus status)
    {
        if (status.State < HostLoginState.Reminder)
        {
            this._told.Clear();
            return;
        }

        var now = Environment.TickCount64;
        foreach (var context in servers.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context))
        {
            foreach (var player in await context.GetPlayersAsync().ConfigureAwait(false))
            {
                if (player.SelectedCharacter is not { } character || player.PlayerState.CurrentState != PlayerState.EnteredWorld)
                {
                    continue;
                }

                var isGameMaster = character.CharacterStatus >= CharacterStatus.GameMaster;
                if (NoticeFor(status, isGameMaster) is not { } notice
                    || (this._told.TryGetValue(character.Name, out var told) && now - told < (isGameMaster ? RemindEvery : TellPlayersEvery).TotalMilliseconds))
                {
                    continue;
                }

                this._told[character.Name] = now;
                await player.ShowBlueMessageAsync(notice.En).ConfigureAwait(false);
                await player.ShowBlueMessageAsync(notice.Vi).ConfigureAwait(false);
            }
        }
    }
}
