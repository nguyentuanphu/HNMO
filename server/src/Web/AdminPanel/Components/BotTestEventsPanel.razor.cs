// <copyright file="BotTestEventsPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static HNMO.Web.AdminPanel.Components.BotTestTexts;

/// <summary>
/// Lets test bots play the events from their start to their end, and shows how each one went.
/// </summary>
public partial class BotTestEventsPanel : ComponentBase, IDisposable
{
    private readonly HashSet<byte> _chosenClasses = [];
    private readonly HashSet<MiniGameType> _chosenEvents = [.. BotTestSettings.AvailableEvents];
    private BotTestRunService? _service;
    private IReadOnlyList<CharacterClass> _classes = [];
    private Timer? _refresh;
    private int _maximumLevel = 400;
    private int _level = 220;
    private int _count = 1;
    private bool _isStarting;
    private bool _wasRunning;
    private string? _message;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private ILogger<BotTestEventsPanel> Logger { get; set; } = null!;

    private bool IsEventRunOn => this._service?.Current is { IsRunning: true, Settings.IsEventRun: true };

    private bool IsLocked => this._isStarting || this._service is { Current.IsRunning: true } or { Plan.IsOver: false };

    private bool CanStart => !this.IsLocked && this._chosenClasses.Count > 0 && this._chosenEvents.Count > 0;

    /// <inheritdoc />
    public void Dispose() => this._refresh?.Dispose();

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._service = this.Services.GetService<BotTestRunService>();
        if (this._service is not { IsAvailable: true } service)
        {
            return;
        }

        var configuration = await service.GetConfigurationAsync().ConfigureAwait(true);
        this._classes = BotTestSettings.GetClasses(configuration);
        this._maximumLevel = configuration.MaximumLevel;
        this._level = Math.Min(this._level, this._maximumLevel);
        this._chosenClasses.UnionWith(this._classes.Select(c => c.Number));
        if (service.Current is { Settings: { IsEventRun: true } settings })
        {
            // The boxes show what the run below them was started with, not the defaults of a new one.
            this._chosenClasses.IntersectWith(settings.ClassNumbers);
            this._level = settings.Level;
            this._count = settings.BotsPerClass;
            this._chosenEvents.IntersectWith(settings.Events);
        }

        this._refresh = new Timer(_ => this.Refresh(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    private static string GetName(MiniGameType type) => type switch
    {
        MiniGameType.DevilSquare => "Devil Square",
        MiniGameType.BloodCastle => "Blood Castle",
        MiniGameType.ChaosCastle => "Chaos Castle",
        _ => type.ToString(),
    };

    private static string GetState(BotTestEventState state) => state switch
    {
        BotTestEventState.NotPossible => L("Not possible: no part for this level, or too few bots", "Không chơi được: không có bậc cho cấp này, hoặc thiếu bot"),
        BotTestEventState.Waiting => L("Begins soon", "Sắp bắt đầu"),
        BotTestEventState.Playing => L("Running", "Đang chạy"),
        BotTestEventState.Finished => L("Finished", "Đã xong"),
        _ => L("Fault, see below", "Có lỗi, xem bên dưới"),
    };

    private static void Choose<T>(HashSet<T> chosen, T item, bool isChosen)
    {
        if (isChosen)
        {
            chosen.Add(item);
        }
        else
        {
            chosen.Remove(item);
        }
    }

    private void Refresh()
    {
        // Once more after the end: the last look shows the finished report.
        var isRunning = this.IsLocked;
        if (isRunning || this._wasRunning)
        {
            this._wasRunning = isRunning;
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }

    private async Task StartAsync()
    {
        if (this._service is not { } service || !this.CanStart)
        {
            return;
        }

        this._message = null;
        this._isStarting = true;
        try
        {
            var settings = new BotTestSettings([.. this._chosenClasses.Order()], this._count, this._level, null, BotTestSettings.MaximumDuration, BotTestParts.EventRun) { Events = [.. this._chosenEvents] };

            // Always at normal speed: the clock of an event can't run faster than for players.
            if (!await service.TryStartAsync(settings, 1).ConfigureAwait(true))
            {
                this._message = L("Another test run goes on, here or in another season.", "Đang có một lượt thử khác, ở đây hoặc ở season khác.");
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The events couldn't start.");
            this._message = L("The test run couldn't start. The server's log says why.", "Không bắt đầu được lượt thử. Nhật ký server ghi lý do.");
        }
        finally
        {
            this._isStarting = false;
        }
    }

    private async Task StopAsync()
    {
        if (this._service is { } service)
        {
            await service.StopAsync().ConfigureAwait(true);
        }
    }
}
