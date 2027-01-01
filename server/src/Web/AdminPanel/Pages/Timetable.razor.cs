// <copyright file="Timetable.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// The timetable: when every event, invasion and world boss starts, as a week with pictures, and what players see of it.
/// </summary>
public partial class Timetable
{
    private const int NextCount = 8;

    private readonly ConditionalWeakTable<TimetableCustomEntry, List<string>> _ownTimes = [];
    private EventScheduleBook? _book;
    private TimetableConfiguration _configuration = new();
    private TimetableCustomEntry? _added;
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;
    private PlugInSettingsEdit? _edit;
    private bool _isShown;
    private bool _isLoading = true;
    private bool _isSaving;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<Timetable> Logger { get; set; } = null!;

    private DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, this._zone);

    private DateOnly Today => DateOnly.FromDateTime(this.Now);

    private string ShownSummary
    {
        get
        {
            var parts = new List<string>();
            if (this._configuration.ShowMiniGames)
            {
                parts.Add(L("events", "sự kiện"));
            }

            if (this._configuration.ShowInvasions)
            {
                parts.Add(L("invasions", "xâm lăng"));
            }

            if (this._configuration.ShowWorldBosses)
            {
                parts.Add(L("world bosses", "boss thế giới"));
            }

            return parts.Count == 0
                ? L("Players only see your own lines.", "Người chơi chỉ thấy các dòng bạn tự thêm.")
                : string.Format(L("Players see the next {0} with place and reward.", "Người chơi thấy {0} sắp tới cùng nơi diễn ra và phần thưởng."), EventText.And(parts));
        }
    }

    private static string L(string english, string vietnamese) => EventText.L(english, vietnamese);

    private bool _loadStarted;

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        this._zone = this.ReadHostZone();
        this._isLoading = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !this._loadStarted)
        {
            this._loadStarted = true;
            _ = this.LoadInBackgroundAsync();
        }

        return Task.CompletedTask;
    }

    private async Task LoadInBackgroundAsync()
    {
        try
        {
            await this.LoadAsync().ConfigureAwait(true);
        }
        finally
        {
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private TimeZoneInfo ReadHostZone()
    {
        string? zoneId = null;
        try
        {
            zoneId = (this.Services.GetService(typeof(IHostSettingsService)) as IHostSettingsService)?.Load().TimeZoneId;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unreadable settings: the computer's own time zone.
        }

        return HostSettings.ResolveTimeZone(zoneId);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<TimetableConfiguration>(
                this.PersistenceContextProvider,
                typeof(TimetablePlugIn),
                default).ConfigureAwait(true);
            this._isShown = isActive;
            this._configuration = saved ?? new TimetableConfiguration();
            this._edit = PlugInSettingsEdit.Of(typeof(TimetablePlugIn), saved, isActive);
            var game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            var book = new EventScheduleBook(this.PersistenceContextProvider, game, this._zone.Id, this.ConfigurationSource);
            await book.LoadAsync().ConfigureAwait(true);
            this._book = book;
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading the timetable."));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private string Detail(EventSchedule item) =>
        $"{item.When} {string.Format(L("Lasts {0} minutes.", "Kéo dài {0} phút."), item.Minutes())}"
        + (item.OtherZone is { } zone ? string.Format(L(" These times are {0}.", " Giờ này theo {0}."), EventText.Zone(zone)) : null);

    private List<(EventSchedule Item, DateTime Start)> Next()
    {
        var now = this.Now;
        return this._book!.Events
            .Where(item => item.Switch.IsOn && item.OtherZone is null)
            .SelectMany(item => Enumerable.Range(0, 8)
                .Select(offset => DateOnly.FromDateTime(now).AddDays(offset))
                .Where(day => item.RunsOn(day.DayOfWeek))
                .SelectMany(day => item.ValidTimes.Select(time => day.ToDateTime(time)))
                .Where(start => start > now)
                .Take(1)
                .Select(start => (Item: item, Start: start)))
            .OrderBy(entry => entry.Start)
            .Take(NextCount)
            .ToList();
    }

    private string StartText(DateTime start)
    {
        var time = start.ToString("HH:mm", CultureInfo.InvariantCulture);
        return (DateOnly.FromDateTime(start).DayNumber - this.Today.DayNumber) switch
        {
            0 => string.Format(L("today {0}", "hôm nay {0}"), time),
            1 => string.Format(L("tomorrow {0}", "ngày mai {0}"), time),
            _ => $"{EventText.DayName(start.DayOfWeek)} {time}",
        };
    }

    private string OwnDetail(TimetableCustomEntry entry) =>
        EventText.Times(this.OwnTimes(entry)) is { Length: > 0 } times
            ? string.Format(L("Every day {0}, for {1} minutes.", "Mỗi ngày {0}, trong {1} phút."), times, entry.DurationMinutes)
            : L("Without a time.", "Chưa có giờ.");

    private List<string> OwnTimes(TimetableCustomEntry entry) =>
        this._ownTimes.GetValue(entry, value => TimetableEngine.ParseTimes(value.ScheduleTimes).Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)).ToList());

    private void KeepOwnTimes(TimetableCustomEntry entry) => entry.ScheduleTimes = string.Join(", ", this.OwnTimes(entry).Order());

    private string Replaces(TimetableCustomEntry entry) => this._book!.Events.Any(item => item.Id == entry.Id) ? entry.Id : string.Empty;

    private void Replace(TimetableCustomEntry entry, string? id) => entry.Id = string.IsNullOrEmpty(id) ? this.NewId() : id;

    private string NewId()
    {
        var number = 1;
        while (this._configuration.CustomEntries.Any(entry => entry.Id == $"custom-{number}"))
        {
            number++;
        }

        return $"custom-{number}";
    }

    private void AddOwn()
    {
        this._added = new TimetableCustomEntry
        {
            Id = this.NewId(),
            NameEn = "Special Event",
            NameVi = "Sự kiện đặc biệt",
            MapsEn = "Lorencia",
            MapsVi = "Lorencia",
            DropsEn = "Special rewards",
            DropsVi = "Quà đặc biệt",
            ScheduleTimes = "20:00",
            DurationMinutes = 30,
        };
        this._configuration.CustomEntries.Add(this._added);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<HNMO.GameLogic.PlugIns.InvasionEvents.InvasionSpawnConfiguration, List<short>> _mobMapsCache = new();
    private readonly HashSet<HNMO.GameLogic.PlugIns.InvasionEvents.InvasionSpawnConfiguration> _editedMobs = [];

    private List<short> MobMaps(HNMO.GameLogic.PlugIns.InvasionEvents.InvasionSpawnConfiguration mob)
    {
        if (!this._mobMapsCache.TryGetValue(mob, out var list))
        {
            list = mob.MapIds.Select(id => (short)id).ToList();
            this._mobMapsCache.Add(mob, list);
        }

        return list;
    }

    private void SyncMobMaps(HNMO.GameLogic.PlugIns.InvasionEvents.InvasionSpawnConfiguration mob)
    {
        this._editedMobs.Add(mob);
        if (this._mobMapsCache.TryGetValue(mob, out var list))
        {
            mob.MapIds = list.Where(id => id >= 0).Select(id => (ushort)id).ToList();
        }
    }

    private void AddMob(IList<HNMO.GameLogic.PlugIns.InvasionEvents.InvasionSpawnConfiguration> mobs)
    {
        var mob = new HNMO.GameLogic.PlugIns.InvasionEvents.InvasionSpawnConfiguration { MonsterId = 0, Count = 1, MapIds = [] };
        mobs.Add(mob);
        this._editedMobs.Add(mob);
    }

    private async Task SaveAsync()
    {
        if (this._book is not null
            && this._book.Events.Concat(this._book.OtherEvents)
                .Any(e => e.InvasionMobs?.Any(m => this._editedMobs.Contains(m) && m.MapIds.Count == 0) == true))
        {
            this.ToastService.ShowError(L(
                "Choose at least one map for every event monster before saving.",
                "Hãy chọn ít nhất một bản đồ cho mỗi quái sự kiện trước khi lưu."));
            return;
        }

        this._isSaving = true;
        try
        {
            // The events come last: they are refused when somebody else changed the same values meanwhile.
            var isShownChanged = this._edit!.IsChanged(this._configuration, this._isShown);
            var hasOtherChanges = isShownChanged && await this._edit.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, this._configuration, this._isShown).ConfigureAwait(true);
            var saved = isShownChanged ? 1 : 0;
            saved += await this._book!.SaveAsync(this.PluginOperations).ConfigureAwait(true);
            this.ToastService.ShowSuccess(saved == 0 ? L("Nothing was changed.", "Không có gì thay đổi.") : L("Saved the timetable.", "Đã lưu lịch sự kiện."));
            if (hasOtherChanges || this._book.HasOtherChanges)
            {
                await this.LoadAsync().ConfigureAwait(true);
            }
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving the timetable."));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
