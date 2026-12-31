// <copyright file="CrywolfContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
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
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, 406 }));
        Assert.That(this.GetTerrain(), Is.EqualTo(8));
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That((data.IsWarRunning, data.WarStart), Is.EqualTo((true, this.World.Clock.UtcNow)));
        Assert.That(await this.TryAsync(player).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.NotActive));
        Assert.That(views.TakeLog(), Has.Some.Contains(PlayerMessage.CrywolfNotify2));
        await this.UpdateAsync(70).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.Contains("The altars open in 4 minutes."));

        await this.UpdateAsync(230).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Ready));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, DarkElf, 341, 341, 341, 406 }));
        log = views.TakeLog();
        Assert.That(log, Has.Some.EqualTo("altars 0 0202020202"));
        Assert.That(log, Has.Some.EqualTo("leaders 0 1"));
        Assert.That(log, Has.Some.EqualTo("crywolf time 150"));
        Assert.That(log, Has.Some.Contains("The attack on Crywolf starts in 3 minutes."));
        Assert.That(log, Has.Some.Contains(PlayerMessage.CrywolfReady));
    }

    /// <summary>It begins by its timetable, only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimetableAsync()
    {
        this.Game.ServerTimeZone = TimeZoneInfo.Utc;
        var now = this.World.Clock.UtcNow;
        this.Settings.StartDays = [now.AddSeconds(10).DayOfWeek];
        this.Settings.StartTimes = [TimeOnly.FromDateTime(now.AddSeconds(10))];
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

    /// <summary>ELT-34, and everything else which prevents a contract, in the order of answer 148.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContractRulesAsync()
    {
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        var (young, youngViews) = await this.ComeAsync("Young", level: 259).ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        views.TakeLog();
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.NotActive));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("contract False 0 02").And.Some.Contains(PlayerMessage.CrywolfNotActive));
        await this.GetReadyAsync().ConfigureAwait(false);
        youngViews.TakeLog();
        Assert.That(await this.TryAsync(young).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.LevelTooLow));
        Assert.That(youngViews.TakeLog(), Has.Some.Contains("Only elves from level 260").And.Some.EqualTo("contract False 0 02"));
        views.TakeLog();
        Assert.That(await this.Event.ContractAltarAsync(elf, 60_000).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.UnknownAltar));
        Assert.That(await this.Event.ContractAltarAsync(elf, this.Get(406).Id).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.UnknownAltar));
        Assert.That(views.TakeLog(), Is.Empty);
        Assert.That(await this.TryAsync(elf, 1).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.WrongPosition));
        await GoAsync(elf, this.EventMap, AltarColumn + 1).ConfigureAwait(false);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.WrongPosition));
        await GoAsync(elf, this.EventMap, AltarColumn).ConfigureAwait(false);
        views.TakeLog();
        youngViews.TakeLog();
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("contract True 0 21").And.Some.EqualTo("altars 0 2102020202").And.Some.Contains("valid in 5 seconds"));
        Assert.That(youngViews.TakeLog(), Has.Some.Contains("Elf begins a contract with altar 1."));

        // Whoever has it already is only told so. For others it isn't free, whoever they are.
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "contract True 0 21" }));
        Assert.That(youngViews.TakeLog(), Is.Empty);
        this.World.Class.Number = 1;
        Assert.That(await this.TryAsync(young).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.NotAvailable));
        Assert.That(await this.TryAsync(young, 1).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.WrongClass));
    }

    /// <summary>Nobody can protect an altar on a mount, even on a broken one. That is checked before the place.</summary>
    /// <param name="number">The number of the pet.</param>
    /// <param name="expected">The expected result at the wrong altar.</param>
    /// <returns>The task.</returns>
    [TestCase(2, CrywolfContractResult.Mounted)]
    [TestCase(3, CrywolfContractResult.Mounted)]
    [TestCase(37, CrywolfContractResult.Mounted)]
    [TestCase(4, CrywolfContractResult.WrongPosition)]
    public async Task MountedAsync(short number, CrywolfContractResult expected)
    {
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        var pet = new Model.Item { Id = Guid.NewGuid(), Durability = 0, Definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = number, Width = 1, Height = 1, Durability = 100 } };
        Assert.That(await elf.Inventory!.AddItemAsync(8, pet).ConfigureAwait(false), Is.True);
        Assert.That(await this.TryAsync(elf, 1).ConfigureAwait(false), Is.EqualTo(expected));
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
        await GoAsync(elf, this.EventMap, AltarColumn + 1).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.ContractedAltarCount, Is.Zero);
        Assert.That(views.TakeLog(), Has.Some.EqualTo("altars 0 0102020202").And.Some.Contains(PlayerMessage.CrywolfBarrierDisappeared));
        this.World.Clock.Advance(9_999);

        // The time counts before the place.
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Cooldown));
        this.World.Clock.Advance(1);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.WrongPosition));
        await GoAsync(elf, this.EventMap, AltarColumn).ConfigureAwait(false);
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
        Assert.That(this.GetTerrain(), Is.EqualTo(8), "The fortress changes later.");
        await this.UpdateAsync(15).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.EndCycle));
        Assert.That(this.GetTerrain(), Is.EqualTo(4));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 406 }));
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
        Assert.That(elf.Inventory!.Items.Count(x => x.Definition is { Group: 14, Number: 13 }), Is.EqualTo(2));
        Assert.That(this.CountRewards(), Is.Zero);
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That((data.IsWarRunning, data.IsOccupied, data.LastBattleEnd), Is.EqualTo((false, false, (DateTime?)this.World.Clock.UtcNow)));
        await GoAsync(elf, this.World.SecondMap.Definition, 20).ConfigureAwait(false);
        await this.UpdateAsync(15).ConfigureAwait(false);
        Assert.That(this.CountRewards(elf.CurrentMap), Is.Zero);
        Assert.That(elf.Inventory!.Items.Count(x => x.Definition is { Group: 14, Number: 13 }), Is.EqualTo(2));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 406 }));
        Assert.That(this.GetTerrain(), Is.Zero);
    }

    /// <summary>The elves get the points for their contracts also after a defeat, but no item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DefeatAsync()
    {
        var (_, views) = await this.FightAsync().ConfigureAwait(false);
        await this.UpdateAsync(600).ConfigureAwait(false);
        await this.UpdateAsync(300).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.Occupation), Is.EqualTo((CrywolfState.End, CrywolfOccupationState.Occupied)));
        Assert.That(views.TakeLog(), Has.Some.EqualTo("heroes Elf 6000 10").And.Some.EqualTo("crywolf rank 3 120000"));
        await this.UpdateAsync(15).ConfigureAwait(false);
        Assert.That(this.CountRewards(), Is.Zero);
    }

    /// <summary>A forced step during the fight lets Balgass come at once, and the next one ends the time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForceFightAsync()
    {
        await this.FightAsync().ConfigureAwait(false);
        await this.UpdateAsync(100).ConfigureAwait(false);
        this.PlugIn.ForceStart();
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Start));
        Assert.That(this.GetInhabitants(), Has.Member(Balgass));
        Assert.That(this.Event.RemainingTime, Is.EqualTo(TimeSpan.FromMinutes(5)));
        this.PlugIn.ForceStart();
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.Occupation), Is.EqualTo((CrywolfState.End, CrywolfOccupationState.Occupied)));
    }

    /// <summary>The altars show their state from the opening to the end of the fight, also to those who come later.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AltarEffectsAsync()
    {
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        Assert.That(Effects(views, 205), Is.EqualTo(new[] { "AltarEnabled True" }));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(Effects(views, 205), Is.Empty);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(Effects(views, 205), Is.EqualTo(new[] { "AltarEnabled False", "AltarAttempt True" }));
        await this.UpdateAsync(4).ConfigureAwait(false);
        Assert.That(Effects(views, 205), Is.EqualTo(new[] { "AltarAttempt False", "AltarContracted True" }));
        var (_, laterViews) = await this.ComeAsync("Later").ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(Effects(laterViews, 205), Is.EqualTo(new[] { "AltarContracted True" }));
        for (var i = 0; i < 2; i++)
        {
            await GoAsync(elf, this.EventMap, AltarColumn + 1).ConfigureAwait(false);
            await this.UpdateAsync(1).ConfigureAwait(false);
            await GoAsync(elf, this.EventMap, AltarColumn).ConfigureAwait(false);
            await this.UpdateAsync(10).ConfigureAwait(false);
            laterViews.TakeLog();
            await this.TryAsync(elf).ConfigureAwait(false);
        }

        var (_, lastViews) = await this.ComeAsync("Last").ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(Effects(lastViews, 205), Is.EqualTo(new[] { "AltarDisabled True" }));
        Assert.That(Effects(laterViews, 205), Is.Empty);
        await this.UpdateAsync(150).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.End));
        Assert.That(Effects(laterViews, 205), Is.EqualTo(new[] { "AltarDisabled False" }));
    }

    /// <summary>A hidden character has an effect and doesn't answer. After a victory it's back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HiddenCharacterAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(this.PlugIn);
        var merchant = this.EventMap.MonsterSpawns.Single(x => x.MonsterDefinition!.Number == Merchant).MonsterDefinition!;
        merchant.NpcWindow = NpcWindow.GuildMaster;
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await GoAsync(elf, this.EventMap, 199).ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(await this.IsAnsweringAsync(elf).ConfigureAwait(false), Is.True);
        views.TakeLog();
        await this.StoreAsync(x => x.IsOccupied = true).ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.EndsWith("NpcHidden True", StringComparison.Ordinal)), Is.EqualTo(new[] { $"crywolf effect {Merchant} NpcHidden True" }));
        Assert.That(await this.IsAnsweringAsync(elf).ConfigureAwait(false), Is.False);
    }

    /// <summary>A usual monster which would appear during the war goes away at once, and comes back after it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LateMonsterAsync()
    {
        this.Spawn(301, SpawnTrigger.Automatic);
        var area = this.EventMap.MonsterSpawns.Last();
        this.EventMap.MonsterSpawns.Remove(area);
        await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.Game.MapInitializer.InitializeSpawnAsync(this.Fortress, area, null).ConfigureAwait(false);
        Assert.That(this.GetInhabitants(), Has.No.Member(301));
        await this.UpdateAsync(150).ConfigureAwait(false);
        await this.UpdateAsync(15).ConfigureAwait(false);
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 301, 406 }));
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
        await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.GetTerrain(), Is.EqualTo(4));
        var (_, views) = await this.ComeAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.EqualTo("crywolf Occupied None").And.None.StartsWith("altars"));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 406 }));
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

    /// <summary>After a victory living monsters are set down to the new maximum. Those with less, summoned ones and those with a fixed health keep theirs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BenefitHealthAsync()
    {
        this.Spawn(301, SpawnTrigger.Automatic);
        this.EventMap.MonsterSpawns.Last().MaximumHealthOverride = 100;
        await this.StoreAsync(x => x.LastBattleEnd = this.World.Clock.UtcNow).ConfigureAwait(false);
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        var wolves = this.Fortress.GetObjects().OfType<Monster>().Where(x => x.Definition.Number == Wolf).ToList();
        await wolves[1].TakeHitAsync(new HitResult(new HitInfo(30, 0, 0)), elf).ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(wolves.Select(x => ((int)x.Attributes[Stats.MaximumHealth], x.CurrentHealth)), Is.EqualTo(new[] { (90, 90), (90, 70) }));
        var other = (Monster)this.Get(301);
        Assert.That(((int)other.Attributes[Stats.MaximumHealth], other.CurrentHealth), Is.EqualTo((100, 100)));

        // When it ends, the health stays.
        this.Settings.IsBenefitActive = false;
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(wolves.Select(x => ((int)x.Attributes[Stats.MaximumHealth], x.CurrentHealth)), Is.EqualTo(new[] { (100, 90), (100, 70) }));
    }

    /// <summary>Another server follows the stored state every five seconds. It has no fight, and nobody can force one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherServerAsync()
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = new ServerGame(this.World, 1, RealmKind.SeasonSix);
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        this.PlugIn.ForceStart();
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That((this.Event.State, this.GetTerrain()), Is.EqualTo((CrywolfState.None, (byte)0)));
        views.TakeLog();
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.NotActive));
        Assert.That(views.TakeLog(), Has.Some.Contains(PlayerMessage.CrywolfNotActive).And.Some.EqualTo("contract False 0 02"));
        await this.StoreAsync(x => (x.IsWarRunning, x.WarStart) = (true, this.World.Clock.UtcNow)).ConfigureAwait(false);
        await this.UpdateAsync(4.9).ConfigureAwait(false);
        Assert.That(this.GetTerrain(), Is.Zero);
        await this.UpdateAsync(0.1).ConfigureAwait(false);
        Assert.That(this.GetTerrain(), Is.EqualTo(8));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, 406 }));
        await this.StoreAsync(x => (x.IsWarRunning, x.IsOccupied) = (false, true)).ConfigureAwait(false);
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(this.GetTerrain(), Is.EqualTo(4));
        Assert.That(this.GetInhabitants(), Is.EqualTo(new[] { Merchant, Wolf, Wolf, 406 }));
    }

    /// <summary>Without a variant the map keeps its usual terrain, and that's logged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingTerrainAsync()
    {
        this.EventMap.TerrainVariants.Clear();
        this.EventMap.TerrainData![3] = 16;
        await this.StoreAsync(x => x.IsOccupied = true).ConfigureAwait(false);
        await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.GetTerrain(), Is.EqualTo(16));
        Assert.That(this.World.Logger.Messages.Single(), Does.Contain("no terrain"));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Players of the arena aren't told about it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaAsync()
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = this.Create(realm: RealmKind.Arena);
        var player = await this.EnterAsync().ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        await this.UpdateAsync().ConfigureAwait(false);
        views.TakeLog();
        this.PlugIn.ForceStart();
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.None.Contains(PlayerMessage.CrywolfNotify1));
    }

    /// <summary>After a defeat some items are found less often, and there can be less experience, but only if that's wanted.</summary>
    /// <param name="isActive">Whether it's wanted.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task PenaltyAsync(bool isActive)
    {
        this.Settings.IsPenaltyActive = isActive;
        this.Settings.JewelDropPenaltyPercentage = 0;
        this.Settings.ExperiencePenaltyPercentage = 50;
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
        this.Settings.JewelDropPenaltyPercentage = 100;
        await this.StoreAsync(x => (x.IsOccupied, x.LastBattleEnd) = (true, this.World.Clock.UtcNow)).ConfigureAwait(false);
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        var args = new MonsterItemDropArgs((AttackableNpcBase)this.Get(Wolf), elf, new Model.Item { Definition = this.World.Configuration.Items.First(x => x is { Group: 14, Number: 13 }) });
        await this.PlugIn.MonsterItemDropAsync(args).ConfigureAwait(false);
        Assert.That(args.Cancel, Is.False);
    }

    private static string[] Effects(PlayerViews views, short number)
    {
        var start = $"crywolf effect {number} ";
        return [.. views.TakeLog().Where(x => x.StartsWith(start, StringComparison.Ordinal)).Select(x => x[start.Length..])];
    }

    private async Task<bool> IsAnsweringAsync(Player player)
    {
        await new TalkNpcAction().TalkToNpcAsync(player, this.Get(Merchant)).ConfigureAwait(false);
        var result = player.OpenedNpc is not null;
        if (result)
        {
            await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
        }

        return result;
    }
}
