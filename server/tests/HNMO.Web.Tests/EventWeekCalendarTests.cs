// <copyright file="EventWeekCalendarTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Bunit;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.Shared.Components.GamePictures;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;

/// <summary>Behavioral bUnit tests for <see cref="EventWeekCalendar"/>.</summary>
[TestFixture]
[NonParallelizable]
public sealed class EventWeekCalendarTests
{
    private CultureInfo _previousCulture = null!;

    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    [Test]
    public void Calendar_RendersEnabledEvents_DetectsClashes_AndSupportsEditAndUndo()
    {
        using var ctx = new BunitContext();
        var changedCount = 0;

        var first = CreateSchedule("bc", "Blood Castle", ["10:00"], isOn: true);
        var second = CreateSchedule("ds", "Devil Square", ["10:00"], isOn: true);
        var fixedEvent = CreateSchedule("cs", "Castle Siege", ["20:00"], isOn: true, fixedReason: "Fixed on siege page");
        var disabled = CreateSchedule("cc", "Chaos Castle", ["12:00"], isOn: false);

        var cut = ctx.Render<EventWeekCalendar>(parameters => parameters
            .Add(p => p.Events, [first, second, fixedEvent, disabled])
            .Add(p => p.Today, new DateOnly(2026, 12, 28))
            .Add(p => p.Changed, () => { changedCount++; return Task.CompletedTask; }));

        // Disabled event is not shown, clash at 10:00 is reported.
        Assert.That(cut.Markup, Does.Contain("1 times of the day with more than one event"));
        Assert.That(cut.FindAll("#week-only option").Select(o => o.TextContent), Does.Not.Contain("Chaos Castle"));
        Assert.That(cut.FindAll("button.week-chip").Select(b => b.GetAttribute("title") ?? string.Empty), Has.None.Contains("Chaos Castle"));

        // Click first chip at 10:00 and shift +15 minutes via button.
        var chips = cut.FindAll("button.week-chip");
        chips[0].Click();
        cut.Find("button[title='15 minutes later']").Click();

        Assert.That(first.Times, Is.EqualTo(new[] { "10:15" }));
        Assert.That(changedCount, Is.EqualTo(1));
        Assert.That(cut.Markup, Does.Not.Contain("1 times of the day with more than one event"));

        // Undo restores 10:00.
        cut.Find("button[title='Put the time back which was moved last']").Click();
        Assert.That(first.Times, Is.EqualTo(new[] { "10:00" }));
        Assert.That(changedCount, Is.EqualTo(2));
    }

    [Test]
    public void Calendar_RejectsDuplicateTime_AndShowsFixedReasonForLockedEvents()
    {
        using var ctx = new BunitContext();
        var item = CreateSchedule("bc", "Blood Castle", ["10:00", "10:15"], isOn: true);
        var locked = CreateSchedule("cs", "Castle Siege", ["20:00"], isOn: true, fixedReason: "Locked by rule");

        var cut = ctx.Render<EventWeekCalendar>(parameters => parameters
            .Add(p => p.Events, [item, locked])
            .Add(p => p.Today, new DateOnly(2026, 12, 28)));

        // ArrowDown on 10:00 tries to move to 10:15, which already exists -> refused.
        var chip = cut.Find("button.week-chip");
        chip.KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.That(item.Times, Is.EqualTo(new[] { "10:00", "10:15" }));

        // Clicking locked event shows FixedReason and no remove button.
        var lockedChip = cut.FindAll("button.week-chip").Last();
        lockedChip.Click();
        Assert.That(cut.Markup, Does.Contain("Locked by rule"));
        Assert.That(cut.FindAll("button[title='The event no longer starts at this time']"), Is.Empty);
    }

    private static EventSchedule CreateSchedule(string id, string title, List<string> times, bool isOn, string? fixedReason = null)
        => new()
        {
            Id = id,
            Title = title,
            Picture = (GamePictureKind.Monster, 0, 0),
            Switch = new EventSwitch(_ => { }, null) { IsOn = isOn },
            Times = times,
            Minutes = () => 15,
            FixedReason = fixedReason,
        };
}
