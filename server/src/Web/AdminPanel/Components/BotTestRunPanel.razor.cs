// <copyright file="BotTestRunPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The quick test run with one bot on the page of the bots. It shows nothing at all on a host which may not use it.
/// </summary>
public partial class BotTestRunPanel : ComponentBase, IDisposable
{
    private BotTestRunService? _service;
    private IReadOnlyList<CharacterClass> _classes = [];
    private IReadOnlyList<GameMapDefinition> _maps = [];
    private Timer? _refresh;
    private int _maximumLevel = 400;
    private byte _class;
    private int _level = 1;
    private int _map = -1;
    private int _speed = 10;
    private int _minutes = 10;
    private bool _isStarting;
    private bool _wasRunning;
    private string? _message;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private ILogger<BotTestRunPanel> Logger { get; set; } = null!;

    private bool IsLocked => this._isStarting || this._service?.Current is { IsRunning: true };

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
        this._maps = BotTestSettings.GetMaps(configuration);
        this._maximumLevel = configuration.MaximumLevel;
        this._class = this._classes.FirstOrDefault()?.Number ?? 0;
        if (service.Current is { } run)
        {
            // The boxes show what the run below them was started with, not the defaults of a new one.
            this._class = run.Settings.ClassNumber;
            this._level = run.Settings.Level;
            this._map = run.Settings.MapNumber ?? -1;
            this._speed = run.Speed;
            this._minutes = (int)run.Settings.Duration.TotalMinutes;
        }

        this._refresh = new Timer(_ => this.Refresh(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string Format(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private static string? GetEnd(BotTestEnd end) => end switch
    {
        BotTestEnd.TimeOver => L("Finished", "Đã xong"),
        BotTestEnd.Stopped => L("Stopped early", "Đã dừng sớm"),
        BotTestEnd.ProcessorLimit => L("Stopped by itself: it needed too much of the processor", "Tự dừng: dùng quá nhiều CPU"),
        BotTestEnd.ServerSlow => L("Stopped by itself: the server became slow", "Tự dừng: máy chủ bị chậm"),
        BotTestEnd.Failed => L("Ended with an error", "Dừng vì lỗi"),
        _ => null,
    };

    private static string GetActivity(BotTestActivity activity) => activity switch
    {
        BotTestActivity.Walking => L("walks", "đang đi"),
        BotTestActivity.Fighting => L("fights", "đang đánh"),
        BotTestActivity.Dead => L("is dead", "đang chết"),
        _ => L("stands", "đang đứng"),
    };

    private void Refresh()
    {
        // Once more after the end: the last look shows the finished report.
        var isRunning = this._service?.Current is { IsRunning: true };
        if (isRunning || this._wasRunning)
        {
            this._wasRunning = isRunning;
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }

    private async Task StartAsync()
    {
        if (this._service is not { } service || this.IsLocked)
        {
            return;
        }

        this._message = null;
        this._isStarting = true;
        try
        {
            var settings = new BotTestSettings(this._class, this._level, this._map < 0 ? null : (short)this._map, TimeSpan.FromMinutes(Math.Clamp(this._minutes, 1, 120)));
            if (!await service.TryStartAsync(settings, this._speed).ConfigureAwait(true))
            {
                this._message = L("Another test run goes on.", "Đang có một lượt thử khác.");
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The test run couldn't start.");
            this._message = L("The test run couldn't start. The server's log says why.", "Không bắt đầu được lượt thử. Nhật ký máy chủ ghi lý do.");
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
