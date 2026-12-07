// <copyright file="TimeSpanFieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Durations in the settings editor show as a number and a readable unit instead of milliseconds (owner decision
/// 6 Dec 2026); the stored <see cref="TimeSpan"/> stays the same.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TimeSpanFieldTests
{
    private CultureInfo _previous = null!;

    /// <summary>English by default.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the language.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._previous;

    /// <summary>The unit is the largest one that shows the value as a whole number, and the text reads back the same.</summary>
    /// <param name="milliseconds">The stored value in milliseconds.</param>
    /// <param name="unit">The expected unit.</param>
    /// <param name="text">The expected number.</param>
    [TestCase(0d, "s", "0")]
    [TestCase(3_600_000d, "h", "1")]
    [TestCase(300_000d, "min", "5")]
    [TestCase(90_000d, "s", "90")]
    [TestCase(1_500d, "ms", "1500")]
    [TestCase(172_800_000d, "d", "2")]
    [TestCase(5_400_000d, "min", "90")]
    public void ShowsTheLargestWholeUnitAndRoundTrips(double milliseconds, string unit, string text)
    {
        var value = TimeSpan.FromMilliseconds(milliseconds);
        var best = TimeSpanUnit.BestFor(value);
        Assert.That(best.Id, Is.EqualTo(unit));
        Assert.That(best.Format(value), Is.EqualTo(text));
        Assert.That(best.TryParse(text, out var back), Is.True);
        Assert.That(back, Is.EqualTo(value));
    }

    /// <summary>Every unit reads its own text back to the same value, also with decimals.</summary>
    [Test]
    public void EveryUnitRoundTrips()
    {
        foreach (var value in new[] { TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(1.5), TimeSpan.FromHours(36), TimeSpan.FromMilliseconds(250) })
        {
            foreach (var unit in TimeSpanUnit.All)
            {
                if (unit.TryParse(unit.Format(value), out var back))
                {
                    Assert.That(back, Is.EqualTo(value).Within(TimeSpan.FromMilliseconds(unit.Length.TotalMilliseconds / 1000)), $"{value} in {unit.Id}");
                }
            }
        }

        Assert.That(TimeSpanUnit.ById("s").TryParse("1,5", out var comma), Is.True);
        Assert.That(comma, Is.EqualTo(TimeSpan.FromSeconds(1.5)));
        Assert.That(TimeSpanUnit.ById("s").TryParse("-1", out _), Is.False);
        Assert.That(TimeSpanUnit.ById("s").TryParse("abc", out _), Is.False);
    }

    /// <summary>
    /// The field shows "15 minutes" for the announcements interval; a new number is read in the shown unit; changing
    /// the unit keeps the stored value and only changes the number shown.
    /// </summary>
    /// <param name="language">The language.</param>
    /// <param name="minutes">The name of the minutes unit.</param>
    /// <param name="seconds">The name of the seconds unit.</param>
    [TestCase("en", "minutes", "seconds")]
    [TestCase("vi", "phút", "giây")]
    public void FieldEditsInTheShownUnit(string language, string minutes, string seconds)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        using var context = new BunitContext();
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var settings = new ServerAnnouncementsConfiguration();
        Assert.That(settings.Interval, Is.EqualTo(TimeSpan.FromMinutes(15)));
        var component = context.Render<CascadingValue<EditContext>>(parameters => parameters
            .Add(cascade => cascade.Value, new EditContext(settings))
            .AddChildContent<TimeSpanField>(field => field
                .Add(value => value.Value, settings.Interval)
                .Add(value => value.ValueExpression, () => settings.Interval)
                .Add(value => value.ValueChanged, value => settings.Interval = value)));

        Assert.That(component.Find("input").GetAttribute("value"), Is.EqualTo("15"));
        Assert.That(component.Find("select option[selected]").TextContent, Is.EqualTo(minutes));

        component.Find("input").Change("20");
        Assert.That(settings.Interval, Is.EqualTo(TimeSpan.FromMinutes(20)));

        component.Find("select").Change("s");
        Assert.That(settings.Interval, Is.EqualTo(TimeSpan.FromMinutes(20)), "the unit only changes the display");
        Assert.That(component.Find("input").GetAttribute("value"), Is.EqualTo("1200"));
        Assert.That(component.Find("select option[selected]").TextContent, Is.EqualTo(seconds));

        component.Find("input").Change("45");
        Assert.That(settings.Interval, Is.EqualTo(TimeSpan.FromSeconds(45)));

        component.Find("input").Change("-3");
        Assert.That(settings.Interval, Is.EqualTo(TimeSpan.FromSeconds(45)), "a wrong number changes nothing");
        Assert.That(component.FindAll(".invalid-feedback"), Has.Count.EqualTo(1));
    }
}
