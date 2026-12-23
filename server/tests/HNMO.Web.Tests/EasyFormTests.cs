// <copyright file="EasyFormTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.Shared.Components.GamePictures;

/// <summary>The shared parts of the event pages: they must keep the format of the saved settings.</summary>
[TestFixture]
public class EasyFormTests
{
    private CultureInfo _culture = null!;

    /// <summary>Uses English texts.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the language.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._culture;

    /// <summary>Without a change of a switch the stored flags stay, even when they don't fit together.</summary>
    [Test]
    public void SwitchesWithoutAChangeStoreNothing()
    {
        bool master = false, first = true;
        var switches = new EventSwitches((() => master, value => master = value));
        var item = switches.Add(() => first, value => first = value);

        switches.Apply();

        Assert.Multiple(() =>
        {
            Assert.That(item.IsOn, Is.False, "the event doesn't run, because the switch above it is off");
            Assert.That(first, Is.True);
            Assert.That(master, Is.False);
        });
    }

    /// <summary>Turning one event on turns on what stands above it, and no other event.</summary>
    [Test]
    public void TurningOneEventOnLeavesTheOthersOff()
    {
        bool active = false, enabled = false, group = false, first = true, second = false, third = true;
        var switches = new EventSwitches((() => active, value => active = value), (() => enabled, value => enabled = value));
        var one = switches.Add(() => first, value => first = value);
        var two = switches.Add(() => second, value => second = value);
        var three = switches.Add(() => third, value => third = value, (() => group, value => group = value));
        two.IsOn = true;

        switches.Apply();

        Assert.Multiple(() =>
        {
            Assert.That((active, enabled, group), Is.EqualTo((true, true, false)));
            Assert.That((first, second, third), Is.EqualTo((false, true, false)), "the others were shown as off, so they stay off");
            Assert.That(one.IsOn || three.IsOn, Is.False);
        });
    }

    /// <summary>An event below a further switch turns that one on, too.</summary>
    [Test]
    public void AGroupIsTurnedOnWithItsEvent()
    {
        bool active = true, group = false, invasion = false;
        var switches = new EventSwitches((() => active, value => active = value));
        var item = switches.Add(() => invasion, value => invasion = value, (() => group, value => group = value));
        item.IsOn = true;
        switches.Apply();
        Assert.That((active, group, invasion), Is.EqualTo((true, true, true)));

        switches.Saved();
        Assert.That(switches.IsChanged, Is.False);
        item.IsOn = false;
        switches.Apply();
        Assert.That((active, group, invasion), Is.EqualTo((true, true, false)), "only the event itself is turned off");
    }

    /// <summary>A time which the game can't read stays in the settings and is shown.</summary>
    [Test]
    public void TimesKeepUnknownTexts()
    {
        using var context = new BunitContext();
        List<string> times = ["20:30", "later"];
        var field = context.Render<DailyTimesField>(parameters => parameters.Add(p => p.Label, "Starts at").Add(p => p.Times, times));

        Assert.That(field.Markup, Does.Contain("later"));
        field.Find("input[type=time]").Change("21:15:00");
        Assert.That(times, Is.EqualTo(new[] { "21:15", "later" }));
        field.Find("input[type=time]").Change(string.Empty);
        Assert.That(times[0], Is.EqualTo("21:15"), "an emptied field keeps the time");
        field.Find(".btn-outline-secondary").Click();
        Assert.That(times, Is.EqualTo(new[] { "21:15", "later", "22:15" }));
    }

    /// <summary>The days keep the format which the events read.</summary>
    [Test]
    public void DaysKeepTheirFormat()
    {
        using var context = new BunitContext();
        var value = "Mon,Wed";
        var field = context.Render<DaysField>(parameters => parameters.Bind(p => p.Value, value, text => value = text!));
        field.Find("button[title=Sunday]").Click();
        Assert.That(value, Is.EqualTo("Sun,Mon,Wed"));

        var month = "16,17";
        var monthField = context.Render<DaysField>(parameters => parameters.Add(p => p.IsMonth, true).Bind(p => p.Value, month, text => month = text!));
        monthField.FindAll("button")[4].Click();
        Assert.That(month, Is.EqualTo("5,16,17"));

        var single = "21";
        var singleField = context.Render<DaysField>(parameters => parameters.Add(p => p.IsMonth, true).Add(p => p.IsSingle, true).Bind(p => p.Value, single, text => single = text!));
        singleField.FindAll("button")[27].Click();
        Assert.That(single, Is.EqualTo("28"));
    }

    /// <summary>An empty text means every day, so the last day can't be taken away.</summary>
    [Test]
    public void TheLastDayStays()
    {
        using var context = new BunitContext();
        var value = "Wed";
        var field = context.Render<DaysField>(parameters => parameters.Bind(p => p.Value, value, text => value = text!));
        field.Find("button[title=Wednesday]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(value, Is.EqualTo("Wed"));
            Assert.That(field.Markup, Does.Contain("One day has to stay"));
        });
    }

    /// <summary>A small number type works, too: the item level is a byte.</summary>
    [Test]
    public void AmountWorksWithSmallNumbers()
    {
        using var context = new BunitContext();
        byte level = 3;
        var field = context.Render<AmountField<byte>>(parameters => parameters.Add(p => p.Max, (byte)15).Bind(p => p.Value, level, value => level = value));
        field.Find("input").Change("99");
        Assert.That(level, Is.EqualTo(15));
    }

    /// <summary>The sentences are the same in both languages, apart from the words.</summary>
    /// <param name="language">The language.</param>
    /// <param name="expected">The expected words.</param>
    [TestCase("en", "100 WCoinC, 5 million Zen and 1 × Jewel of Soul")]
    [TestCase("vi", "100 WCoinC, 5 triệu Zen và 1 × Jewel of Soul")]
    public void RewardIsASentence(string language, string expected)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Assert.That(EventText.Reward(100, CashShopCoinType.WCoinC, 5_000_000, "Jewel of Soul"), Is.EqualTo(expected));
    }

    /// <summary>Every picture which a page names itself exists; a missing one would be an empty box.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    [TestCase(14, 13)]
    [TestCase(13, 37)]
    [TestCase(14, 15)]
    [TestCase(14, 90)]
    public void ItemPictureExists(int group, int number) => Assert.That(GamePictureSheets.FindItem(group, number), Is.Not.Null);
}
