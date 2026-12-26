// <copyright file="BotTestBigRunPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.EasyForm;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using static HNMO.Web.AdminPanel.Components.BotTestTexts;

/// <summary>
/// The big test run on the page of the bots: several bots of each class, every part of the game, a report at the end. It shows
/// nothing at all on a host which may not use it.
/// </summary>
public partial class BotTestBigRunPanel : ComponentBase, IDisposable
{
    private static readonly IReadOnlyList<BotTestParts> AllParts = [.. Enum.GetValues<BotTestParts>().Where(part => BitOperations.IsPow2((int)part) && BotTestSettings.AvailableParts.HasFlag(part))];

    private readonly HashSet<byte> _chosenClasses = [];
    private BotTestRunService? _service;
    private IReadOnlyList<CharacterClass> _classes = [];
    private IReadOnlyDictionary<short, GameMapDefinition> _maps = new Dictionary<short, GameMapDefinition>();
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;
    private Timer? _refresh;
    private int _maximumLevel = 400;
    private BotTestParts _parts = BotTestParts.All;
    private int _count = 5;
    private int _level = 1;
    private int _speed = 10;
    private int _minutes = 60;
    private DateTime? _startsAt;
    private short _shownMap = -1;
    private bool _wasActive;
    private string? _message;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    private bool IsBigRunOn => this._service?.Current is { IsRunning: true, Settings.IsBigRun: true };

    private bool IsWaiting => this._service?.Plan is { IsOver: false };

    private bool IsLocked => this.IsWaiting || this._service?.Current is { IsRunning: true };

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
        this._maps = configuration.Maps.Where(map => map.Discriminator == 0).DistinctBy(map => map.Number).ToDictionary(map => map.Number);
        this._maximumLevel = configuration.MaximumLevel;
        this._zone = this.ReadHostZone();
        this._chosenClasses.UnionWith(this._classes.Select(c => c.Number));
        if ((service.Plan is { IsOver: false } plan ? (plan.Settings, plan.Speed) : service.Current is { Settings.IsBigRun: true } run ? (run.Settings, run.Speed) : default) is ({ } settings, var speed))
        {
            // The boxes show what the run was started with, not the defaults of a new one.
            this._chosenClasses.IntersectWith(settings.ClassNumbers);
            this._count = settings.BotsPerClass;
            this._level = settings.Level;
            this._parts = settings.Parts;
            this._speed = speed;
            this._minutes = (int)settings.Duration.TotalMinutes;
        }

        this._refresh = new Timer(_ => this.Refresh(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    private static IEnumerable<IGrouping<(short MapNumber, string Map), BotTestParticipant>> GetMaps(BotTestRun run)
        => run.Bots.Where(bot => bot.Latest is not null).GroupBy(bot => (bot.Latest!.MapNumber, bot.Latest.Map)).OrderByDescending(group => group.Count()).ThenBy(group => group.Key.MapNumber);

    /// <summary>X runs from the top to the bottom, Y from the left to the right, as everywhere in the panel.</summary>
    private static string GetStyle(BotTestSample place)
        => string.Create(CultureInfo.InvariantCulture, $"top:{(place.X + 0.5) / 2.56:0.##}%;left:{(place.Y + 0.5) / 2.56:0.##}%");

    private (short Number, string Name)? GetShownMap(BotTestRun run)
    {
        var maps = GetMaps(run).Select(group => group.Key).ToList();
        return maps.Count == 0 ? null
            : maps.FirstOrDefault(map => map.MapNumber == this._shownMap) is { Map: not null } chosen ? chosen
            : maps[0];
    }

    private MapPlaceTerrain? GetTerrain(short number) => MapPlaceTerrain.Of(this._maps.GetValueOrDefault(number));

    private string LocalTime(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, this._zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private TimeZoneInfo ReadHostZone()
    {
        string? zoneId = null;
        try
        {
            zoneId = this.Services.GetService<IHostSettingsService>()?.Load().TimeZoneId;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unreadable settings: the computer's own time zone.
        }

        return HostSettings.ResolveTimeZone(zoneId);
    }

    private void Choose(byte classNumber, bool isChosen)
    {
        if (isChosen)
        {
            this._chosenClasses.Add(classNumber);
        }
        else
        {
            this._chosenClasses.Remove(classNumber);
        }
    }

    private void Choose(BotTestParts part, bool isChosen) => this._parts = isChosen ? this._parts | part : this._parts & ~part;

    private void Refresh()
    {
        if (this._service?.Plan is { IsOver: true, Failure: not null })
        {
            this._message = L("The test run couldn't start. The server's log says why.", "Không bắt đầu được lượt thử. Nhật ký máy chủ ghi lý do.");
        }

        // Once more after the end: the last look shows the finished report.
        var isActive = this.IsLocked;
        if (isActive || this._wasActive)
        {
            this._wasActive = isActive;
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }

    private void Start()
    {
        if (this._service is not { } service || this.IsLocked || this._chosenClasses.Count == 0)
        {
            return;
        }

        this._message = null;
        var startsAt = DateTime.UtcNow;
        if (this._startsAt is { } local)
        {
            // An hour which the change to summer time leaves out counts as the hour after it.
            local = DateTime.SpecifyKind(this._zone.IsInvalidTime(local) ? local.AddHours(1) : local, DateTimeKind.Unspecified);
            startsAt = TimeZoneInfo.ConvertTimeToUtc(local, this._zone);
            if (startsAt < DateTime.UtcNow.AddMinutes(-1))
            {
                this._message = L("This time is over already. Choose a later one, or leave it empty to start now.", "Giờ này đã qua. Hãy chọn giờ khác, hoặc để trống để chạy ngay.");
                return;
            }
        }

        var settings = new BotTestSettings([.. this._chosenClasses.Order()], this._count, this._level, null, TimeSpan.FromMinutes(Math.Clamp(this._minutes, 1, 120)), this._parts | BotTestParts.Hunt);
        if (!service.TryPlan(settings, this._speed, startsAt))
        {
            this._message = L("Another test run goes on.", "Đang có một lượt thử khác.");
        }

        this._wasActive = true;
    }

    private async Task StopAsync()
    {
        if (this._service is { } service)
        {
            await service.StopAsync().ConfigureAwait(true);
        }
    }
}
