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
    private string _stored = string.Empty;
    private bool _isShown;
    private bool _wasShown;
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

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._zone = this.ReadHostZone();
        await this.LoadAsync().ConfigureAwait(true);
    }

    private static string Serialize(TimetableConfiguration configuration)
    {
        var holder = new PlugInConfiguration();
        holder.SetConfiguration(configuration, null);
        return holder.CustomConfiguration ?? "{}";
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
            this._isShown = this._wasShown = isActive;
            this._configuration = saved ?? new TimetableConfiguration();
            this._stored = Serialize(this._configuration);
            var game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            var book = new EventScheduleBook(this.PersistenceContextProvider, game, this._zone.Id);
            await book.LoadAsync().ConfigureAwait(true);
            this._book = book;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading the timetable.");
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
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

    private async Task SaveAsync()
    {
        this._isSaving = true;
        try
        {
            // The events come last: they are refused when somebody else changed the same values meanwhile.
            var saved = await this.SaveShownAsync().ConfigureAwait(true);
            saved += await this._book!.SaveAsync(this.PluginOperations).ConfigureAwait(true);
            this.ToastService.ShowSuccess(saved == 0 ? L("Nothing was changed.", "Không có gì thay đổi.") : L("Saved the timetable.", "Đã lưu lịch sự kiện."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving the timetable.");
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task<int> SaveShownAsync()
    {
        var id = typeof(TimetablePlugIn).GUID;
        var json = Serialize(this._configuration);
        var isChanged = json != this._stored;
        if (isChanged)
        {
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, this._configuration, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, this._configuration, json, true, token, default).ConfigureAwait(true);
            }

            this._stored = json;
        }

        if (this._isShown == this._wasShown)
        {
            return isChanged ? 1 : 0;
        }

        var switching = await this.PluginOperations.SetActiveAsync(id, this._isShown, false, null, default).ConfigureAwait(true);
        if (switching["confirmationToken"]?.GetValue<string>() is { } switchToken)
        {
            await this.PluginOperations.SetActiveAsync(id, this._isShown, true, switchToken, default).ConfigureAwait(true);
        }

        this._wasShown = this._isShown;
        return 1;
    }
}
