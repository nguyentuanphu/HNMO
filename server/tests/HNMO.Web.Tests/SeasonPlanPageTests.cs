// <copyright file="SeasonPlanPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Pages;

/// <summary>Tests of the page <see cref="SeasonPlan"/>.</summary>
[TestFixture]
public class SeasonPlanPageTests
{
    /// <summary>Everything else stays when one value is changed, also a boss which isn't in the list and the seconds of a date.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<SeasonPlan>(".sp-stage");
        cut.Find("#sp-1-players").Change("7");
        page.SaveAndCompare(cut, "#sp-save", c => c.Stages[1].RequiredPlayersCount = 7);
    }

    /// <summary>A date is written in the time zone of the plan and stored in UTC.</summary>
    [Test]
    public void DatesAreInTheTimeZoneOfThePlan()
    {
        using var page = CreatePage();
        var cut = page.Render<SeasonPlan>(".sp-stage");
        Assert.That(cut.Find("#sp-0-date").GetAttribute("value"), Is.EqualTo("2026-11-01T11:00"));
        cut.Find("#sp-0-date").Change("2026-07-02T09:30");
        cut.Find("#sp-1-date").Change(string.Empty);
        page.SaveAndCompare(cut, "#sp-save", c => c.Stages[0].UnlockAtUtc = new DateTime(2026, 7, 1, 23, 30, 0, DateTimeKind.Utc));
    }

    /// <summary>Opening a stage works at once and keeps what isn't saved yet; the sentences follow.</summary>
    [Test]
    public void OpeningAStageKeepsUnsavedChanges()
    {
        using var page = CreatePage();
        var cut = page.Render<SeasonPlan>(".sp-stage");
        Assert.That(cut.Find(".event-card__summary").TextContent, Does.Contain("0 of 2 stage(s) are open").And.Contain("Second wings and Third wings"));
        cut.Find("#sp-1-en").Change("Not saved yet");
        cut.Find("#sp-0-Fenrir").Change(true);
        cut.Find("#sp-0-unlock").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#sp-0-lock"), Has.Count.EqualTo(1)));
        Assert.That(cut.Find("#sp-1-en").GetAttribute("value"), Is.EqualTo("Not saved yet"));
        Assert.That(cut.Find(".event-card__summary").TextContent, Does.Contain("1 of 2 stage(s) are open").And.Contain("Third wings").And.Not.Contain("Second wings"));
        page.SaveAndCompare(
            cut,
            "#sp-save",
            c =>
            {
                c.Stages[1].NameEn = "Not saved yet";
                c.Stages[0].Unlocks.Add(SeasonFeatureGate.Fenrir);
            });
    }

    /// <summary>Two stages with the same inner name aren't saved.</summary>
    [Test]
    public void EveryStageNeedsItsOwnName()
    {
        using var page = CreatePage("vi");
        var cut = page.Render<SeasonPlan>(".sp-stage");
        var before = page.PlugIn.CustomConfiguration;
        cut.Find("#sp-1-id").Change("ONE");
        cut.Find("#sp-save").Click();
        Assert.That(page.Toasts.Invocations.Select(i => $"{i.Method.Name}: {i.Arguments[0]}"), Has.Some.StartWith(nameof(IToastService.ShowError) + ": Chưa lưu"));
        Assert.That(page.PlugIn.CustomConfiguration, Is.EqualTo(before));
    }

    private static EasyPageHarness<IPeriodicTaskPlugIn, SeasonPlanPlugIn, SeasonPlanConfiguration> CreatePage(string language = "en") =>
        new(
            file => new SeasonPlanConfiguration
            {
                FileName = file,
                TimeZone = "Australia/Sydney",
                AnnounceInGame = false,
                Stages =
                [
                    new() { Id = "one", NameEn = "One", NameVi = "Một", DescriptionEn = "First", DescriptionVi = "Đầu", Unlocks = [SeasonFeatureGate.Wing2], UnlockAtUtc = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), MaxBoxLevel = 2 },
                    new() { Id = "two", NameEn = "Two", NameVi = "Hai", Unlocks = [SeasonFeatureGate.Wing3], RequiredBossId = "gone", RequiredBossKills = 3, RequiredPlayerLevel = 300, RequiredPlayersCount = 5 },
                ],
            },
            language);
}
