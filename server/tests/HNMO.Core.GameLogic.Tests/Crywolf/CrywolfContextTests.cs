// <copyright file="CrywolfContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the course of the fight for Crywolf.</summary>
[TestFixture]
internal class CrywolfContextTests : CrywolfTestBase
{
    /// <summary>The states until the fight, who is in the fortress, and what is told.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CourseAsync()
    {
        var (player, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.None));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 406 }));
        views.TakeLog();
        this.PlugIn.ForceStart();
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Notify1));
        var log = views.TakeLog();
        Assert.That(log, Has.Some.EqualTo("crywolf Peace Notify1"));
        Assert.That(log, Has.Some.Contains(PlayerMessage.CrywolfNotify1));
        await this.UpdateAsync(69).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.None.Contains(PlayerMessage.CrywolfNotify1));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.Contains(PlayerMessage.CrywolfNotify1));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 406 }));

        await this.UpdateAsync(529).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Notify1));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Notify2));
        Assert.That(this.Event.Occupation, Is.EqualTo(CrywolfOccupationState.War));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { 406 }));
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That((data.IsWarRunning, data.WarStart), Is.EqualTo((true, this.World.Clock.UtcNow)));
        Assert.That(await this.TryAsync(player).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.NotActive));
        views.TakeLog();
        await this.UpdateAsync(70).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.Contains("The altars open in 4 minutes."));

        await this.UpdateAsync(230).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Ready));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { DarkElf, 341, 341, 341, 406 }));
        log = views.TakeLog();
        Assert.That(log, Has.Some.EqualTo("altars 0 0202020202"));
        Assert.That(log, Has.Some.EqualTo("leaders 0 1"));
        Assert.That(log, Has.Some.EqualTo("crywolf time 150"));
        Assert.That(log, Has.Some.Contains("The attack on Crywolf starts in 3 minutes."));
    }

    /// <summary>It begins by its timetable, only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimetableAsync()
    {
        this.Game.ServerTimeZone = TimeZoneInfo.Utc;
        var now = this.World.Clock.UtcNow;
        this.Settings.Days = [now.AddSeconds(10).DayOfWeek];
        this.Settings.Timetable = [TimeOnly.FromDateTime(now.AddSeconds(10))];
        await this.UpdateAsync().ConfigureAwait(false);
        await this.UpdateAsync(9).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.None));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Notify1));
        for (var i = 0; i < 5; i++)
        {
            // To the end, which comes without a contract.
            this.PlugIn.ForceStart();
            await this.UpdateAsync().ConfigureAwait(false);
        }

        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.None));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.None));
    }

    /// <summary>ELT-34, and everything else which prevents a contract.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContractRulesAsync()
    {
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        var (young, youngViews) = await this.ComeAsync("Young", level: 259).ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        Assert.That(await this.TryAsync(young).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.LevelTooLow));
        Assert.That(youngViews.TakeLog(), Has.Some.Contains("Only elves from level 260").And.Some.EqualTo("contract False 0 02"));
        Assert.That(await this.Event.ContractAltarAsync(elf, 60_000).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.UnknownAltar));
        Assert.That(await this.Event.ContractAltarAsync(elf, this.Get(406).Id).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.UnknownAltar));
        Assert.That(await this.TryAsync(elf, 1).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.WrongPosition));
        views.TakeLog();
        youngViews.TakeLog();
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("contract True 0 21").And.Some.EqualTo("altars 0 2102020202").And.Some.Contains("valid in 5 seconds"));
        Assert.That(youngViews.TakeLog(), Has.Some.Contains("Elf begins a contract with altar 1."));
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.NotAvailable));
        this.World.Class.Number = 1;
        Assert.That(await this.TryAsync(young).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.WrongClass));
    }

    /// <summary>A contract is valid after five seconds. When the elf goes away it ends, and the altar needs some time. The second one is the last.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContractAsync()
    {
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        await this.UpdateAsync(4).ConfigureAwait(false);
        Assert.That(this.Event.ContractedAltarCount, Is.Zero);
        views.TakeLog();
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.ContractedAltarCount, Is.EqualTo(1));
        Assert.That(this.Event.ShieldPercentage, Is.EqualTo(50));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("altars 50 1102020202").And.Some.Contains(PlayerMessage.CrywolfBarrierCreated));
        await GoAsync(elf, this.EventMap, AltarColumn + 2).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.ContractedAltarCount, Is.Zero);
        Assert.That(views.TakeLog(), Has.Some.EqualTo("altars 0 0102020202").And.Some.Contains(PlayerMessage.CrywolfBarrierDisappeared));
        await GoAsync(elf, this.EventMap, AltarColumn + 1).ConfigureAwait(false);
        this.World.Clock.Advance(9_999);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Cooldown));
        this.World.Clock.Advance(1);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        await GoAsync(elf, this.EventMap, AltarColumn + 3).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.EqualTo("altars 0 3002020202"));
        await GoAsync(elf, this.EventMap, AltarColumn).ConfigureAwait(false);
        this.World.Clock.Advance(20_000);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.NotAvailable));
    }

    /// <summary>SMS-22: without any contract the fight is lost at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutContractAsync()
    {
        var (_, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.UpdateAsync(150).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.End));
        Assert.That(this.Event.Occupation, Is.EqualTo(CrywolfOccupationState.Occupied));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("crywolf Occupied End").And.Some.EqualTo("crywolf rank 0 0").And.Some.Contains(PlayerMessage.CrywolfDefenseFailed));
        await this.UpdateAsync(15).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.EndCycle));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Wolf, Wolf, 406 }));
        await this.UpdateAsync(9).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.EndCycle));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.None));
        Assert.That(this.Event.IsPenaltyActive, Is.False);
        this.Settings.IsPenaltyActive = true;
        Assert.That(this.Event.IsPenaltyActive, Is.True);
        Assert.That(this.CountRewards(), Is.Zero);
    }

    /// <summary>The last contract which ends during the fight loses it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastContractLostAsync()
    {
        var (elf, _) = await this.FightAsync().ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Start));
        await GoAsync(elf, this.World.SecondMap.Definition, 20).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.Occupation), Is.EqualTo((CrywolfState.End, CrywolfOccupationState.Occupied)));
    }

    /// <summary>RSS-28: Balgass comes after ten minutes. Whoever protects an altar and is a hero gets two items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VictoryAsync()
    {
        var (elf, views) = await this.FightAsync().ConfigureAwait(false);
        await KillAsync((AttackableNpcBase)this.Get(DarkElf), elf).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.Contains("Your score: 3000").And.Some.Contains("Dark elf 1 was killed by Elf."));
        await this.UpdateAsync(599).ConfigureAwait(false);
        Assert.That(this.GetInhabitants(), Has.No.Member(Balgass));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.GetInhabitants(), Has.Member(Balgass));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("leaders 100 0").And.Some.Contains(PlayerMessage.CrywolfBalgassAppeared));
        await KillAsync((AttackableNpcBase)this.Get(Balgass), elf).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.Occupation), Is.EqualTo((CrywolfState.End, CrywolfOccupationState.Peace)));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("crywolf rank 4 1800000").And.Some.EqualTo("heroes Elf 16000 10").And.Some.Contains("Your rank: S. You get 1800000 experience."));
        Assert.That(this.CountRewards(), Is.EqualTo(1));
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That((data.IsWarRunning, data.IsOccupied, data.LastBattleEnd), Is.EqualTo((false, false, (DateTime?)this.World.Clock.UtcNow)));
        await GoAsync(elf, this.World.SecondMap.Definition, 20).ConfigureAwait(false);
        await this.UpdateAsync(15).ConfigureAwait(false);
        Assert.That(this.CountRewards(elf.CurrentMap), Is.EqualTo(1));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 406 }));
    }

    /// <summary>SMS-23: the death of Balgass counts even if nobody protects an altar any more.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BalgassFirstAsync()
    {
        var (elf, _) = await this.FightAsync().ConfigureAwait(false);
        await this.UpdateAsync(600).ConfigureAwait(false);
        var balgass = (AttackableNpcBase)this.Get(Balgass);
        await GoAsync(elf, this.World.SecondMap.Definition, 20).ConfigureAwait(false);
        await KillAsync(balgass, elf).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.Occupation), Is.EqualTo((CrywolfState.End, CrywolfOccupationState.Peace)));
    }

    /// <summary>After fifteen minutes the fight is lost if Balgass lives. If it never came, it's won.</summary>
    /// <param name="comes">Whether Balgass comes.</param>
    /// <param name="expected">The expected state.</param>
    /// <returns>The task.</returns>
    [TestCase(true, CrywolfOccupationState.Occupied)]
    [TestCase(false, CrywolfOccupationState.Peace)]
    public async Task TimeIsUpAsync(bool comes, CrywolfOccupationState expected)
    {
        if (!comes)
        {
            this.Settings.BalgassWaveNumber = 99;
        }

        await this.FightAsync().ConfigureAwait(false);
        await this.UpdateAsync(600).ConfigureAwait(false);
        await this.UpdateAsync(299).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Start));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.Occupation), Is.EqualTo((CrywolfState.End, expected)));
    }

    /// <summary>Whoever comes to the fortress is told how it stands.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArrivalAsync()
    {
        await this.StoreAsync(x => x.IsOccupied = true).ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        var (_, views) = await this.ComeAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.EqualTo("crywolf Occupied None").And.None.StartsWith("altars"));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Wolf, Wolf, 406 }));
        await this.GetReadyAsync().ConfigureAwait(false);
        var (_, laterViews) = await this.ComeAsync("Later").ConfigureAwait(false);
        Assert.That(laterViews.TakeLog(), Has.Some.EqualTo("crywolf War Ready").And.Some.EqualTo("altars 0 0202020202").And.Some.EqualTo("crywolf time 150"));
    }

    /// <summary>A fight which was going on when the server ended is over. The classic realm has no event at all.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartAsync()
    {
        await this.StoreAsync(x => (x.IsWarRunning, x.WarStart) = (true, this.World.Clock.UtcNow)).ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.Event.Occupation, Is.EqualTo(CrywolfOccupationState.Peace));
        var classic = this.Create(realm: RealmKind.Classic);
        await using (classic.ConfigureAwait(false))
        {
            await this.PlugIn.ExecuteTaskAsync(classic).ConfigureAwait(false);
            Assert.That(CrywolfPlugIn.GetContext(classic), Is.Null);
        }
    }

    /// <summary>SMS-25: without any result nothing changes. After a victory all monsters have less health, and tickets for events are easier to make.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BenefitAsync()
    {
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        var wolf = (Monster)this.Get(Wolf);
        Assert.That((this.Event.HasBattleResult, this.Event.IsBenefitActive, CrywolfPlugIn.GetChaosRateBenefit(this.Game)), Is.EqualTo((false, false, (byte)0)));
        Assert.That(wolf.Attributes[Stats.MaximumHealth], Is.EqualTo(100));
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(elf).ConfigureAwait(false);
        await this.UpdateAsync(145).ConfigureAwait(false);
        await this.UpdateAsync(600).ConfigureAwait(false);
        await KillAsync((AttackableNpcBase)this.Get(Balgass), elf).ConfigureAwait(false);
        await this.UpdateAsync(15).ConfigureAwait(false);
        Assert.That(this.Event.IsBenefitActive, Is.True);
        Assert.That(this.Game.RateTuning.GetEventTicketBonus(elf), Is.EqualTo(5));
        wolf = (Monster)this.Get(Wolf);
        Assert.That((wolf.Attributes[Stats.MaximumHealth], wolf.CurrentHealth), Is.EqualTo((90f, 90)));

        // The next fight ends the advantages.
        await this.UpdateAsync(10).ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        Assert.That(this.Event.IsBenefitActive, Is.False);
        Assert.That(((Monster)this.Get(DarkElf)).Attributes[Stats.MaximumHealth], Is.EqualTo(100));
    }

    /// <summary>After a defeat some items are found less often, and there can be less experience, but only if that's wanted.</summary>
    /// <param name="isActive">Whether it's wanted.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task PenaltyAsync(bool isActive)
    {
        this.Settings.IsPenaltyActive = isActive;
        this.Settings.PenaltyDropPercentage = 0;
        this.Settings.PenaltyExperiencePercentage = 50;
        await this.StoreAsync(x => (x.IsOccupied, x.LastBattleEnd) = (true, this.World.Clock.UtcNow)).ConfigureAwait(false);
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        var wolf = (AttackableNpcBase)this.Get(Wolf);
        foreach (var (number, isPenalty) in new[] { (13, true), (99, false) })
        {
            var item = new Model.Item { Definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = (short)number } };
            var args = new MonsterItemDropArgs(wolf, elf, item);
            await this.PlugIn.MonsterItemDropAsync(args).ConfigureAwait(false);
            Assert.That(args.Cancel, Is.EqualTo(isActive && isPenalty));
        }

        var experience = new ExperienceCalculationArgs(elf, wolf, 1000);
        await this.PlugIn.CalculateExperienceAsync(experience).ConfigureAwait(false);
        Assert.That(experience.Experience, Is.EqualTo(isActive ? 500 : 1000));
    }

    /// <summary>All penalty items which are left stay with 100 percent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullDropsAsync()
    {
        this.Settings.IsPenaltyActive = true;
        this.Settings.PenaltyDropPercentage = 100;
        await this.StoreAsync(x => (x.IsOccupied, x.LastBattleEnd) = (true, this.World.Clock.UtcNow)).ConfigureAwait(false);
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        var args = new MonsterItemDropArgs((AttackableNpcBase)this.Get(Wolf), elf, new Model.Item { Definition = this.World.Configuration.Items.First(x => x is { Group: 14, Number: 13 }) });
        await this.PlugIn.MonsterItemDropAsync(args).ConfigureAwait(false);
        Assert.That(args.Cancel, Is.False);
    }
}
