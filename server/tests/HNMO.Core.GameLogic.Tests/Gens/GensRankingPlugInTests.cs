// <copyright file="GensRankingPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Gens;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests when the ranking of the gens is made.</summary>
[TestFixture]
internal class GensRankingPlugInTests : GameContextTestBase
{
    /// <summary>At once, every two hours, and when somebody forces it. Without the gens there is none.</summary>
    [Test]
    public async Task TimesAsync()
    {
        var plugIn = new GensRankingPlugIn();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(GensMember), false))
        {
            var member = context.CreateNew<GensMember>();
            (member.Gens, member.Contribution) = (GensType.Vanert, 10_000);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.True);
        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.False);
        this.World.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds - 1);
        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.False);
        this.World.Clock.Advance(1);
        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.True);
        plugIn.ForceStart();
        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.True);
        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.False);
    }

    /// <summary>Runs the plug-in, and finds out whether it has made the ranking.</summary>
    private async Task<bool> RunAsync(GensRankingPlugIn plugIn)
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(GensMember), false);
        var member = (await context.GetAsync<GensMember>().ConfigureAwait(false)).Single();
        member.RankingPosition = 0;
        await context.SaveChangesAsync().ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        return (await context.GetAsync<GensMember>().ConfigureAwait(false)).Single().RankingPosition == 1;
    }
}
