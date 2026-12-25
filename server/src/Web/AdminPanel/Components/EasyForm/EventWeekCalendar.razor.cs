// <copyright file="EventWeekCalendar.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

/// <summary>
/// The week view of the timetable. The times belong to the day, not to one date: moving one moves it on every day of the event.
/// </summary>
public partial class EventWeekCalendar
{
    private readonly Dictionary<Chip, ElementReference> _chips = [];
    private int _week;
    private int _day;
    private string _onlyId = string.Empty;
    private string? _message;
    private Chip? _selected;
    private Chip? _focus;
    private (EventSchedule Item, string Text)? _dragged;
    private (EventSchedule Item, string From, string To)? _undo;

    /// <summary>Gets or sets the events; those which are off aren't shown.</summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<EventSchedule> Events { get; set; } = [];

    /// <summary>Gets or sets the date of today at the host.</summary>
    [Parameter, EditorRequired]
    public DateOnly Today { get; set; }

    /// <summary>Gets or sets the callback after a time was changed.</summary>
    [Parameter]
    public EventCallback Changed { get; set; }

    private DateOnly Monday => this.Today.AddDays(-DayIndex(this.Today.DayOfWeek) + (7 * this._week));

    private (EventSchedule Item, string Text, TimeOnly Time)? Selected =>
        this._selected is { } chip && this.Find(chip.Id) is { } item && item.Times.Contains(chip.Text) && EventText.ParseTime(chip.Text) is { } time
            ? (item, chip.Text, time)
            : null;

    /// <inheritdoc />
    protected override void OnInitialized() => this._day = DayIndex(this.Today.DayOfWeek);

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // A moved picture stands in another box, so the keyboard has to follow it there.
        if (this._focus is { } chip && this._chips.TryGetValue(chip, out var element))
        {
            this._focus = null;
            await element.FocusAsync().ConfigureAwait(true);
        }
    }

    private static int DayIndex(DayOfWeek day) => ((int)day + 6) % 7;

    private static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private EventSchedule? Find(string id) => this.Events.FirstOrDefault(item => item.Id == id);

    private IEnumerable<EventSchedule> Shown() =>
        this.Events.Where(item => item.Switch.IsOn && (this._onlyId.Length == 0 || item.Id == this._onlyId));

    private IEnumerable<(EventSchedule Item, string Text, TimeOnly Time)> At(int day, int hour) =>
        this.Shown().Where(item => item.RunsOn(EventText.Week[day]))
            .SelectMany(item => item.Times.Distinct().Select(text => (Item: item, Text: text, Time: EventText.ParseTime(text))))
            .Where(entry => entry.Time?.Hour == hour)
            .Select(entry => (entry.Item, entry.Text, entry.Time!.Value))
            .OrderBy(entry => entry.Value);

    /// <summary>The times at which two events begin on the same day.</summary>
    private SortedDictionary<TimeOnly, List<EventSchedule>> Clashes()
    {
        var result = new SortedDictionary<TimeOnly, List<EventSchedule>>();
        var starts = this.Shown().Where(item => item.OtherZone is null).SelectMany(item => item.ValidTimes.Select(time => (time, item)));
        foreach (var group in starts.GroupBy(start => start.time, start => start.item))
        {
            var together = group.Where(item => group.Any(other => other != item && EventText.Week.Any(day => item.RunsOn(day) && other.RunsOn(day)))).ToList();
            if (together.Count > 1)
            {
                result.Add(group.Key, together);
            }
        }

        return result;
    }

    private string DayTitle(int day) =>
        $"{EventText.DayName(EventText.Week[day], true)} {this.Monday.AddDays(day).ToString(EventText.L("d MMM", "d/M"), CultureInfo.CurrentUICulture)}";

    private string DayClass(int day) =>
        (day == this._day ? "week-calendar__day--shown" : "week-calendar__day") + (this.Monday.AddDays(day) == this.Today ? " week-calendar__today" : null);

    private string ChipTitle(EventSchedule item, string text, bool isClash) =>
        string.Format(EventText.L("{0}, {1}, lasts {2} minutes.", "{0}, {1}, kéo dài {2} phút."), text, item.Title, item.Minutes())
        + (item.OtherZone is { } zone ? " " + EventText.Zone(zone) + "." : null)
        + (isClash ? EventText.L(" Another event starts at the same time.", " Có sự kiện khác bắt đầu cùng lúc.") : null)
        + (item.FixedReason is { } reason ? " " + reason : null);

    private bool IsSelected(EventSchedule item, string text) => this._selected is { } chip && chip.Id == item.Id && chip.Text == text;

    private void Select(Chip chip) => this._selected = this._selected == chip ? null : chip;

    private Task DropAsync(int hour)
    {
        if (this._dragged is not { } dragged || EventText.ParseTime(dragged.Text) is not { } time)
        {
            return Task.CompletedTask;
        }

        this._dragged = null;
        return this.MoveAsync(dragged.Item, dragged.Text, new TimeOnly(hour, time.Minute), null);
    }

    private Task KeyAsync(KeyboardEventArgs args, EventSchedule item, Chip chip)
    {
        var minutes = args.Key switch
        {
            "ArrowUp" => -15,
            "ArrowDown" => 15,
            _ => 0,
        };
        return minutes == 0 || EventText.ParseTime(chip.Text) is not { } time
            ? Task.CompletedTask
            : this.MoveAsync(item, chip.Text, time.AddMinutes(minutes), chip.Day);
    }

    private Task ShiftAsync(int minutes) =>
        this.Selected is { } selected ? this.MoveAsync(selected.Item, selected.Text, selected.Time.AddMinutes(minutes), null) : Task.CompletedTask;

    private Task TypeAsync(ChangeEventArgs args) =>
        this.Selected is { } selected && args.Value?.ToString() is { Length: >= 5 } text && EventText.ParseTime(text[..5]) is { } time
            ? this.MoveAsync(selected.Item, selected.Text, time, null)
            : Task.CompletedTask;

    private async Task RemoveAsync()
    {
        if (this.Selected is { } selected)
        {
            selected.Item.Times.RemoveAll(text => text == selected.Text);
            this._selected = null;
            this._undo = null;
            this._message = string.Format(EventText.L("{0} no longer starts at {1}. Save to keep it.", "{0} không còn bắt đầu lúc {1}. Bấm Lưu để giữ thay đổi."), selected.Item.Title, selected.Text);
            await this.Changed.InvokeAsync().ConfigureAwait(true);
        }
    }

    private async Task UndoAsync()
    {
        if (this._undo is { } undo && EventText.ParseTime(undo.From) is { } time)
        {
            await this.MoveAsync(undo.Item, undo.To, time, null).ConfigureAwait(true);
            this._undo = null;
        }
    }

    private async Task MoveAsync(EventSchedule item, string from, TimeOnly target, int? focusDay)
    {
        var to = Format(target);
        var index = item.Times.IndexOf(from);
        if (index < 0 || from == to)
        {
            return;
        }

        if (item.FixedReason is { } reason)
        {
            this._message = reason;
            return;
        }

        if (item.Times.Contains(to))
        {
            this._message = string.Format(EventText.L("{0} already starts at {1}.", "{0} đã có giờ {1} rồi."), item.Title, to);
            return;
        }

        item.Times[index] = to;
        this._undo = (item, from, to);
        this._selected = this._selected is { } chip && chip.Id == item.Id && chip.Text == from ? chip with { Text = to } : this._selected;
        this._focus = focusDay is { } day ? new Chip(item.Id, to, day) : null;
        this._message = string.Format(
            EventText.L("{0} starts at {1} instead of {2}: {3} Save to keep it.", "{0} bắt đầu lúc {1} thay vì {2}: {3} Bấm Lưu để giữ thay đổi."),
            item.Title,
            to,
            from,
            item.When);
        await this.Changed.InvokeAsync().ConfigureAwait(true);
    }

    private sealed record Chip(string Id, string Text, int Day);
}
