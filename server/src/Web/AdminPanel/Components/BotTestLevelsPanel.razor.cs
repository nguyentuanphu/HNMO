// <copyright file="BotTestLevelsPanel.razor.cs" company="HNMO">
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
/// Lets test bots level up to a goal, and shows how long each class needs.
/// </summary>
public partial class BotTestLevelsPanel : ComponentBase, IDisposable
{
    private readonly HashSet<byte> _chosenClasses = [];
    private BotTestRunService? _service;
    private IReadOnlyList<CharacterClass> _classes = [];
    private Timer? _refresh;
    private int _maximumLevel = 400;
    private int _level = 1;
    private int _target = 100;
    private int _count = 2;
    private int _speed = BotTestSettings.MaximumLevelSpeed;
    private int _minutes = 60;
    private bool _isStarting;
    private bool _wasRunning;
    private string? _message;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private ILogger<BotTestLevelsPanel> Logger { get; set; } = null!;

    private bool IsLevelRunOn => this._service?.Current is { IsRunning: true, Settings.IsLevelRun: true };

    private bool IsLocked => this._isStarting || this._service is { Current.IsRunning: true } or { Plan.IsOver: false };

    private bool CanStart => !this.IsLocked && this._chosenClasses.Count > 0 && this._level < this._target;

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
        this._target = Math.Min(this._target, this._maximumLevel);
        this._chosenClasses.UnionWith(this._classes.Select(c => c.Number));
        if (service.Current is { Settings: { IsLevelRun: true } settings } run)
        {
            // The boxes show what the run below them was started with, not the defaults of a new one.
            this._chosenClasses.IntersectWith(settings.ClassNumbers);
            this._level = settings.Level;
            this._count = settings.BotsPerClass;
            this._target = settings.TargetLevel;
            this._speed = run.Speed;
            this._minutes = (int)settings.Duration.TotalMinutes;
        }

        this._refresh = new Timer(_ => this.Refresh(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    private static string Describe(BotTestLevelStep step, int bots)
    {
        if (step.Reached == 0)
        {
            return "-";
        }

        var hours = (int)step.Time.TotalHours;
        var time = hours > 0
            ? L($"{hours} h {step.Time.Minutes} min", $"{hours} giờ {step.Time.Minutes} phút")
            : L($"{step.Time.Minutes} min", $"{step.Time.Minutes} phút");
        return step.Reached == bots ? time : $"{time} ({step.Reached}/{bots})";
    }

    private static string? GetEndText(BotTestEnd end)
        => end == BotTestEnd.TimeOver ? L("Time was over before all reached the goal", "Hết giờ trước khi tất cả đạt cấp") : GetEnd(end);

    private void Choose(byte number, bool isChosen)
    {
        if (isChosen)
        {
            this._chosenClasses.Add(number);
        }
        else
        {
            this._chosenClasses.Remove(number);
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
            var settings = new BotTestSettings([.. this._chosenClasses.Order()], this._count, this._level, null, TimeSpan.FromMinutes(Math.Clamp(this._minutes, 1, 120)), BotTestParts.LevelRun) { TargetLevel = this._target };

            if (!await service.TryStartAsync(settings, Math.Clamp(this._speed, 1, BotTestSettings.MaximumLevelSpeed)).ConfigureAwait(true))
            {
                this._message = L("Another test run goes on, here or in another season.", "Đang có một lượt thử khác, ở đây hoặc ở season khác.");
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The levelling run couldn't start.");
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
