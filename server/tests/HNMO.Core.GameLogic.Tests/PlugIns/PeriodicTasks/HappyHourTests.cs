// <copyright file="HappyHourTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns.PeriodicTasks;

using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests for the happy hour.</summary>
[TestFixture]
internal sealed class HappyHourTests : GameContextTestBase
{
    /// <summary>It comes four times a day for two hours.</summary>
    [Test]
    public void Defaults()
    {
        var settings = (HappyHourConfiguration)new HappyHourPlugIn().CreateDefaultConfig();
        Assert.That(settings.Timetable, Is.EqualTo(new TimeOnly[] { new(2, 0), new(8, 0), new(14, 0), new(20, 0) }));
        Assert.That(
            (settings.TaskDuration, settings.PreStartMessageDelay, settings.ExperienceMultiplier, settings.ItemDropBonusPercent, settings.ExcellentDropBonusPerTenThousand),
            Is.EqualTo((TimeSpan.FromHours(2), TimeSpan.Zero, 1.5f, 15, 5)));
    }

    /// <summary>During it there is more experience, and more items, and everybody hears of the beginning.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RatesAsync()
    {
        (this.World.Configuration.ExperienceRate, this.World.Configuration.MasterExperienceRate) = (10, 4);
        var plugIn = new HappyHourPlugIn();
        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        views.TakeLog();
        Assert.That(this.GetRates(), Is.EqualTo((10f, 4f, 1d, 0d)));

        plugIn.ForceStart();
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.GetRates(), Is.EqualTo((10f, 4f, 1d, 0d)));
        plugIn.ForceStart();
        await this.RunAsync(plugIn, 2).ConfigureAwait(false);
        Assert.That(this.GetRates(), Is.EqualTo((15f, 6f, 1.15, 0.0005)));
        Assert.That(this.Game.ExperienceRates, Is.EqualTo(new ServerExperienceRates(15, 6)));
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "GoldenCenter: Happy hour has begun!" }));

        this.World.Clock.Advance((2 * 3600 * 1000) - 1);
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.GetRates().Normal, Is.EqualTo(15f));
        this.World.Clock.Advance(1);
        Assert.That(this.GetRates(), Is.EqualTo((10f, 4f, 1d, 0d)), "It ends without its plug-in.");
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.Empty);
    }

    /// <summary>A second forced start ends it. The settings can have their own messages, and nothing gets negative.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SettingsAsync()
    {
        this.World.Configuration.ExperienceRate = 10;
        var plugIn = new HappyHourPlugIn
        {
            Configuration = new() { TaskDuration = TimeSpan.FromHours(1), StartMessage = "Go!", EndMessage = "Over.", ExperienceMultiplier = -1, ItemDropBonusPercent = -200, ExcellentDropBonusPerTenThousand = -5 },
        };
        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        views.TakeLog();
        await this.RunAsync(plugIn).ConfigureAwait(false);
        plugIn.ForceStart();
        await this.RunAsync(plugIn, 2).ConfigureAwait(false);
        Assert.That(this.GetRates(), Is.EqualTo((0f, 0f, 0d, 0d)));
        plugIn.ForceStart();
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.GetRates().Normal, Is.EqualTo(10f));
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "GoldenCenter: Go!", "GoldenCenter: Over." }));
    }

    private (float Normal, float Master, double Items, double Excellent) GetRates()
    {
        var drops = this.Game.DropRates.GetRates(this.World.FirstMap);
        return (this.Game.ExperienceRate, this.Game.MasterExperienceRate, drops.HappyHourItems, drops.ExcellentBonus);
    }

    private async Task RunAsync(HappyHourPlugIn plugIn, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }
    }
}
