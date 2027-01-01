// <copyright file="EventSchedule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.Web.Shared.Components.GamePictures;

/// <summary>Fixed recipient mode shown when an event has no winner-vs-finishers selector.</summary>
public enum ExtraPrizeFixedRecipient
{
    /// <summary>Everybody who finished the event receives it.</summary>
    AllFinishers = 0,

    /// <summary>Whoever defeats the boss receives it.</summary>
    BossKiller = 1,

    /// <summary>The winner receives it (with no separate finisher tier).</summary>
    Winner = 2,
}

/// <summary>An event with its daily times, as the timetable shows and changes it.</summary>
public sealed class EventSchedule
{
    /// <summary>Gets the id of the event on the timetable of the website.</summary>
    public required string Id { get; init; }

    /// <summary>Gets the name.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the picture: its monster, or what players need to get in.</summary>
    public required (GamePictureKind Kind, int Group, int Number) Picture { get; init; }

    /// <summary>Gets the switch of the event.</summary>
    public required EventSwitch Switch { get; init; }

    /// <summary>Gets the daily times as "HH:mm"; the list itself is changed.</summary>
    public required List<string> Times { get; init; }

    /// <summary>Gets a function which tells whether the event runs on a day of the week.</summary>
    public Func<DayOfWeek, bool> RunsOn { get; init; } = _ => true;

    /// <summary>Gets a function which returns how long it lasts, in minutes.</summary>
    public required Func<int> Minutes { get; init; }

    /// <summary>Gets a function which changes how long it lasts; <see langword="null"/>, when that's changed on its own page.</summary>
    public Action<int>? SetMinutes { get; init; }

    /// <summary>Gets why the times can't be changed here; <see langword="null"/>, when they can.</summary>
    public string? FixedReason { get; init; }

    /// <summary>Gets the page with all settings of the event.</summary>
    public string? Page { get; init; }

    /// <summary>Gets the time zone of the event, when it isn't the one of the host.</summary>
    public string? OtherZone { get; init; }

    /// <summary>Gets the reward settings of "Find the GM".</summary>
    public FindTheGmConfiguration? FindTheGm { get; init; }

    /// <summary>Gets the spawn list of an invasion event (monsters, counts, maps).</summary>
    public IList<InvasionSpawnConfiguration>? InvasionMobs { get; init; }

    /// <summary>Gets what each winner gets, when the host can choose it here.</summary>
    public PrizeBag? WinnerPrize { get; init; }

    /// <summary>Gets the optional extra prize edited on the timetable, or <see langword="null"/> when hidden or unavailable.</summary>
    public ExtraEventPrize? ExtraPrize { get; init; }

    /// <summary>Gets a value indicating whether the event can choose between winners and everybody who finished.</summary>
    public bool HasWinnerChoice { get; init; } = true;

    /// <summary>Gets which fixed recipient wording applies when <see cref="HasWinnerChoice"/> is <see langword="false"/>.</summary>
    public ExtraPrizeFixedRecipient FixedRecipient { get; init; } = ExtraPrizeFixedRecipient.AllFinishers;

    /// <summary>Gets a description used for unscheduled events without daily times.</summary>
    public string? ScheduleDetailOverride { get; init; }

    /// <summary>Gets the valid times in order.</summary>
    public IEnumerable<TimeOnly> ValidTimes => this.Times.Select(EventText.ParseTime).OfType<TimeOnly>().Distinct().Order();

    /// <summary>Gets when it runs, in one sentence.</summary>
    public string When => EventText.Times(this.Times) is { Length: > 0 } times
        ? $"{EventText.Days(this.RunsOn)} {times}."
        : EventText.L("There is no time yet, so it never starts by itself.", "Chưa có giờ nào nên sự kiện không tự bắt đầu.");
}
