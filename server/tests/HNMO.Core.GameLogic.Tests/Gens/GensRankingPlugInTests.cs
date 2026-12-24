// <copyright file="GensRankingPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Gens;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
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

    /// <summary>The game servers of a process share one ranking, and each one tells its own players, but only if something has changed.</summary>
    [Test]
    public async Task ServersAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.GensMember = player.PersistenceContext.CreateNew<GensMember>();
        (player.GensMember.CharacterId, player.GensMember.Gens, player.GensMember.Contribution) = (player.SelectedCharacter!.Id, GensType.Vanert, 10_000);
        GensRegister.ShowInfo(player);
        var views = (PlayerViews)player.ViewPlugIns;
        var otherGame = this.Create();
        var (first, second) = (new GensRankingPlugIn(), new GensRankingPlugIn());
        views.TakeLog();
        await first.ExecuteTaskAsync(otherGame).ConfigureAwait(false);
        Assert.That((player.GensMember.RankingPosition, views.TakeLog().Length), Is.EqualTo((1, 0)));
        await second.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "gens Vanert 10000 1 1" }));
        first.ForceStart();
        await first.ExecuteTaskAsync(otherGame).ConfigureAwait(false);
        await second.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.Empty);

        // This one is only made once, although both have their tick after two hours.
        this.World.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
        await first.ExecuteTaskAsync(otherGame).ConfigureAwait(false);
        var places = GensRanking.Get(this.Game).Places;
        await second.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(GensRanking.Get(this.Game).Places, Is.SameAs(places));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>After an error it's tried again, but only after the interval.</summary>
    [Test]
    public async Task ErrorAsync()
    {
        var plugIn = new GensRankingPlugIn();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(GensMember), false))
        {
            context.CreateNew<GensMember>().Gens = GensType.Duprian;
        }

        var settings = GensRegister.GetSettings(this.Game)!;
        var ranks = settings.Ranks;
        settings.Ranks = null!;
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        settings.Ranks = ranks;
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(1));
        this.World.Logger.Errors.Clear();
        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.False);
        this.World.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
        Assert.That(await this.RunAsync(plugIn).ConfigureAwait(false), Is.True);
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
