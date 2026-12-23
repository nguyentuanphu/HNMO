// <copyright file="MiniGameViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views.MiniGames;

/// <summary>Tests what the client gets to know about mini games.</summary>
[TestFixture]
internal class MiniGameViewTests : ViewTestBase
{
    private static readonly TimeSpan Remaining = TimeSpan.FromSeconds(257.5);

    /// <summary>The example MINIGAME-SCORE-01: the fifth byte says which result it is.</summary>
    [Test]
    public async Task ScoresAsync()
    {
        Assert.That(await this.ShowOneAsync<IBloodCastleScoreTableViewPlugin>(x => x.ShowScoreTableAsync(true, "Somebody12", 258, 259, 260)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 1D 93 01 FF {Text("Somebody12", 12)} 02010000 03010000 04010000")));
        Assert.That(await this.ShowOneAsync<IBloodCastleScoreTableViewPlugin>(x => x.ShowScoreTableAsync(false, "Me", -1, -2, -3)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 1D 93 00 FF {Text("Me", 12)} 00000000 00000000 00000000")));
        Assert.That(await this.ShowOneAsync<IChaosCastleScoreTableViewPlugin>(x => x.ShowScoreTableAsync(true, "Me", 258, 259, 260)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 1D 93 01 FE {Text("Me", 12)} 02010000 04010000 03010000")));
    }

    /// <summary>The ranking has room for ten players.</summary>
    [Test]
    public async Task RankingAsync()
    {
        Assert.That(await ShowAsync([]).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 93 03 00")));
        Assert.That(await ShowAsync([("First", 258, 259, 260), ("Second", 1, 2, 3)]).ConfigureAwait(false), Is.EqualTo(Hex($"C1 35 93 03 02 {Text("First", 12)} 02010000 03010000 04010000 {Text("Second", 12)} 01000000 02000000 03000000")));
        var many = await ShowAsync([.. Enumerable.Range(1, 11).Select(x => ($"P{x}", x, x, x))]).ConfigureAwait(false);
        Assert.That((many.Length, many[1], many[4], many[^4]), Is.EqualTo((245, 245, 10, 10)));

        Task<byte[]> ShowAsync((string, int, int, int)[] scores) => this.ShowOneAsync<IMiniGameScoreTableViewPlugin>(x => x.ShowScoreTableAsync(3, scores));
    }

    /// <summary>Both castles use the same packet with other states.</summary>
    [Test]
    public async Task CastleStatesAsync()
    {
        foreach (var (status, expected) in new[] { (BloodCastleStatus.Started, 0), (BloodCastleStatus.GateNotDestroyed, 1), (BloodCastleStatus.Ended, 2), (BloodCastleStatus.GateDestroyed, 4) })
        {
            Assert.That(await this.ShowOneAsync<IBloodCastleStateViewPlugin>(x => x.UpdateStateAsync(status, Remaining, 259, 260, null, null)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0D 9B {expected:X2} 0201 0301 0401 FF00 FF")));
        }

        foreach (var (status, expected) in new[] { (ChaosCastleStatus.Started, 5), (ChaosCastleStatus.Running, 6), (ChaosCastleStatus.Ended, 7), (ChaosCastleStatus.RunningShrinkingStageOne, 8), (ChaosCastleStatus.RunningShrinkingStageTwo, 9), (ChaosCastleStatus.RunningShrinkingStageThree, 10) })
        {
            Assert.That(await this.ShowOneAsync<IChaosCastleStateViewPlugin>(x => x.UpdateStateAsync(status, Remaining, 259, 260)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0D 9B {expected:X2} 0201 0301 0401 FFFF FF")));
        }

        Assert.That(await this.ShowOneAsync<IBloodCastleStateViewPlugin>(x => x.UpdateStateAsync(BloodCastleStatus.GateDestroyed, TimeSpan.FromDays(2), 70_000, -1, this.Player, new Item { Level = 2 })).ConfigureAwait(false), Is.EqualTo(Hex("C1 0D 9B 04 FFFF FFFF 0000 0002 03")));
    }

    /// <summary>More than 62 areas need another packet.</summary>
    [Test]
    public async Task TerrainAsync()
    {
        foreach (var (attribute, expected) in new[] { (TerrainAttributeType.Safezone, 1), (TerrainAttributeType.Character, 2), (TerrainAttributeType.Blocked, 4), (TerrainAttributeType.NoGround, 8), (TerrainAttributeType.Water, 16) })
        {
            Assert.That((await ShowAsync(attribute, true, [(1, 2, 3, 4), (5, 6, 7, 8)]).ConfigureAwait(false)).Single(), Is.EqualTo(Hex($"C1 0F 46 00 {expected:X2} 00 02 01020304 05060708")));
        }

        Assert.That((await ShowAsync(TerrainAttributeType.Blocked, false, [(1, 2, 3, 4)]).ConfigureAwait(false)).Single(), Is.EqualTo(Hex("C1 0B 46 00 04 01 01 01020304")));
        var many = await ShowAsync(TerrainAttributeType.Blocked, false, [.. Enumerable.Range(1, 63).Select(x => ((byte)x, (byte)0, (byte)0, (byte)0))]).ConfigureAwait(false);
        Assert.That(many.Select(x => (x.Length, x[6], x[7])), Is.EqualTo(new[] { (255, 62, 1), (11, 1, 63) }));

        Task<List<byte[]>> ShowAsync(TerrainAttributeType attribute, bool isSet, (byte, byte, byte, byte)[] areas) => this.ShowAsync<IChangeTerrainAttributesViewPlugin>(x => x.ChangeAttributesAsync(attribute, isSet, areas));
    }

    /// <summary>The states which the client knows.</summary>
    /// <param name="type">The type of the game.</param>
    /// <param name="open">The number for the open entrance.</param>
    /// <param name="closed">The number for the closed entrance.</param>
    /// <param name="playing">The number for the running game.</param>
    /// <param name="ended">The number for the end.</param>
    [TestCase(MiniGameType.DevilSquare, 1, 0, 2, null)]
    [TestCase(MiniGameType.BloodCastle, 4, 3, 5, 6)]
    [TestCase(MiniGameType.ChaosCastle, 11, 10, 12, 13)]
    [TestCase(MiniGameType.Doppelganger, null, 17, null, 19)]
    [TestCase(MiniGameType.IllusionTemple, null, null, null, null)]
    [TestCase(MiniGameType.Kanturu, null, null, null, null)]
    [TestCase(MiniGameType.ImperialGuardian, null, null, null, null)]
    [TestCase(MiniGameType.Undefined, null, null, null, null)]
    public async Task StateAsync(MiniGameType type, int? open, int? closed, int? playing, int? ended)
    {
        foreach (var (state, expected) in new[] { (MiniGameState.Undefined, null), (MiniGameState.Open, open), (MiniGameState.Closed, closed), (MiniGameState.Playing, playing), (MiniGameState.Ended, ended), (MiniGameState.Disposed, null) })
        {
            var packets = await this.ShowAsync<IUpdateMiniGameStateViewPlugIn>(x => x.UpdateStateAsync(type, state)).ConfigureAwait(false);
            Assert.That(packets, Is.EqualTo(expected is { } number ? (byte[][])[Hex($"C1 04 92 {number:X2}")] : []), $"{state}");
        }
    }

    /// <summary>The minutes until a game opens.</summary>
    /// <param name="type">The type of the game.</param>
    /// <param name="seconds">The time; <c>null</c> if it isn't known.</param>
    /// <param name="players">The number of players.</param>
    /// <param name="expected">The rest of the packet.</param>
    [TestCase(MiniGameType.DevilSquare, 0, 0, "01 00 00 00")]
    [TestCase(MiniGameType.DevilSquare, 1, 5, "01 01 05 00")]
    [TestCase(MiniGameType.BloodCastle, 120, 255, "02 02 FF 00")]
    [TestCase(MiniGameType.BloodCastle, 60 * 300, 256, "02 2C FF 00")]
    [TestCase(MiniGameType.BloodCastle, 280, 0, "02 06 00 00")]
    [TestCase(MiniGameType.BloodCastle, 260, 0, "02 05 00 00")]
    [TestCase(MiniGameType.BloodCastle, 270, 0, "02 05 00 00")]
    [TestCase(MiniGameType.BloodCastle, 330, 0, "02 07 00 00")]
    [TestCase(MiniGameType.BloodCastle, -300, 0, "02 00 00 00")]
    [TestCase(MiniGameType.ChaosCastle, 60 * 70_000, 0, "04 FF 00 FF")]
    [TestCase(MiniGameType.BloodCastle, null, -1, "02 FF 00 00")]
    [TestCase(MiniGameType.ChaosCastle, 60 * 258, 3, "04 01 03 02")]
    [TestCase(MiniGameType.ChaosCastle, null, 3, "04 FF 03 FF")]
    [TestCase(MiniGameType.IllusionTemple, 60, 3, "05 01 03 00")]
    [TestCase(MiniGameType.Doppelganger, 59, 3, "06 02 03 00")]
    public async Task OpeningStateAsync(MiniGameType type, int? seconds, int players, string expected)
    {
        var packets = await this.ShowAsync<IShowMiniGameOpeningStatePlugIn>(x => x.ShowOpeningStateAsync(type, seconds is { } time ? TimeSpan.FromSeconds(time) : null, players)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { Hex($"C1 07 91 {expected}") }));
    }

    /// <summary>Games without an opening state are refused.</summary>
    /// <param name="type">The type of the game.</param>
    [TestCase(MiniGameType.Kanturu)]
    [TestCase(MiniGameType.ImperialGuardian)]
    public void NoOpeningState(MiniGameType type)
        => Assert.That(() => new HNMO.GameServer.RemoteView.MiniGames.ShowMiniGameOpeningStateViewPlugIn(this.Player).ShowOpeningStateAsync(type, null, 0), Throws.TypeOf<ArgumentOutOfRangeException>());

    /// <summary>The answer to a player who wants to enter. Each game has its own packet and numbers.</summary>
    /// <param name="type">The type of the game.</param>
    /// <param name="head">The begin of the packet.</param>
    /// <param name="expected">The numbers of all results in their order; FF if nothing is sent.</param>
    [TestCase(MiniGameType.DevilSquare, "C1 04 90", "00 01 02 03 04 05 01 01")]
    [TestCase(MiniGameType.BloodCastle, "C1 04 9A", "00 01 02 03 04 05 01 01")]
    [TestCase(MiniGameType.ChaosCastle, "C1 05 AF 01", "00 01 02 01 01 05 07 08")]
    [TestCase(MiniGameType.IllusionTemple, "C1 05 BF 00", "00 03 01 03 03 04 03 07")]
    [TestCase(MiniGameType.Doppelganger, "C1 05 BF 0E", "00 01 02 01 01 02 01 03")]
    [TestCase(MiniGameType.Kanturu, "C1 05 D1 01", "01 00 00 00 00 00 00 00")]
    [TestCase(MiniGameType.ImperialGuardian, "C1 0C F7 02", "FF 01 01 01 06 03 01 01")]
    public async Task EnterResultAsync(MiniGameType type, string head, string expected)
    {
        foreach (var (result, number) in Enum.GetValues<EnterResult>().Zip(Hex(expected)))
        {
            if (number == 0xFF)
            {
                Assert.That(await this.ShowAsync<IShowMiniGameEnterResultPlugIn>(x => x.ShowResultAsync(type, result)).ConfigureAwait(false), Is.Empty);
                continue;
            }

            var packet = await this.ShowOneAsync<IShowMiniGameEnterResultPlugIn>(x => x.ShowResultAsync(type, result)).ConfigureAwait(false);
            Assert.That(packet, Is.EqualTo(Hex($"{head} {number:X2} {(type == MiniGameType.ImperialGuardian ? new string('0', 14) : string.Empty)}")), $"{result}");
        }
    }

    /// <summary>Without a game there is no answer.</summary>
    [Test]
    public async Task EnterResultOfNoGameAsync()
        => Assert.That(await this.ShowAsync<IShowMiniGameEnterResultPlugIn>(x => x.ShowResultAsync(MiniGameType.Undefined, EnterResult.Failed)).ConfigureAwait(false), Is.Empty);

    /// <summary>The Illusion Temple.</summary>
    [Test]
    public async Task IllusionTempleAsync()
    {
        foreach (var (state, expected) in new[] { (IllusionTempleEventStatus.WaitingRoom, 0), (IllusionTempleEventStatus.Preparation, 1), (IllusionTempleEventStatus.BattleStarted, 2), (IllusionTempleEventStatus.Ended, 3) })
        {
            Assert.That(await this.ShowOneAsync<IIllusionTempleEventStateViewPlugIn>(x => x.ChangeEventStateAsync(5, state)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 BF 09 05 {expected:X2}")));
        }

        Assert.That(await this.ShowOneAsync<IIllusionTempleStateViewPlugin>(x => x.UpdateStateAsync(Remaining, 3, 4, IllusionTempleTeam.IllusionForces, [(0x0102, 45, 6, 7), (0x0103, 46, 8, 9)], (0x0104, 10, 11))).ConfigureAwait(false), Is.EqualTo(Hex("C1 1A BF 01 0201 0401 0A 0B 03 04 01 02 0201 2D 06 07 00 0301 2E 08 09 00")));
        Assert.That(await this.ShowOneAsync<IIllusionTempleStateViewPlugin>(x => x.UpdateStateAsync(Remaining, 3, 4, IllusionTempleTeam.AlliedForces, [], null)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0E BF 01 0201 FFFF FF FF 03 04 00 00")));
        var many = await this.ShowOneAsync<IIllusionTempleStateViewPlugin>(x => x.UpdateStateAsync(Remaining, 3, 4, default, [.. Enumerable.Repeat(((ushort)1, (byte)2, (byte)3, (byte)4), 41)], null)).ConfigureAwait(false);
        Assert.That((many.Length, many[13]), Is.EqualTo((254, 40)));
        Assert.That(await this.ShowOneAsync<IIllusionTempleHolyItemRelicsViewPlugIn>(x => x.ShowHolyItemRelicsAsync(0x0102, "Somebody12")).ConfigureAwait(false), Is.EqualTo(Hex($"C1 10 BF 08 0201 {Text("Somebody12", 10)}")));
        Assert.That(await this.ShowOneAsync<IIllusionTempleSkillPointUpdateViewPlugin>(x => x.UpdateSkillPointsAsync(9)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 BF 06 09")));
        Assert.That(await this.ShowOneAsync<IIllusionTempleSkillUsageResultViewPlugin>(x => x.ShowSkillUsageResultAsync(true, 210, 0x0102, 0x0304)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0C BF 02 01 00D2 00 0201 0403")));
        Assert.That((await this.ShowOneAsync<IIllusionTempleSkillUsageResultViewPlugin>(x => x.ShowSkillUsageResultAsync(false, 210, 0x0102, 0x0304)).ConfigureAwait(false))[4], Is.Zero);
        Assert.That(await this.ShowOneAsync<IIllusionTempleSkillEndedViewPlugin>(x => x.ShowSkillEndedAsync(210, 0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 BF 07 00D2 0201")));
        Assert.That(await this.ShowOneAsync<IShowIllusionTempleUserCountViewPlugIn>(x => x.ShowUserCountAsync([1, 2, 3, 4, 5, 256, 7])).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A BF 03 01 02 03 04 05 FF")));
        Assert.That(await this.ShowOneAsync<IShowIllusionTempleUserCountViewPlugIn>(x => x.ShowUserCountAsync([1])).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A BF 03 01 00 00 00 00 00")));
    }

    /// <summary>The result of the Illusion Temple has room for twelve players.</summary>
    [Test]
    public async Task IllusionTempleScoreAsync()
    {
        Assert.That(await ShowAsync([("First", 45, IllusionTempleTeam.AlliedForces, 25, 258), ("Second", 46, IllusionTempleTeam.IllusionForces, 23, -1)]).ConfigureAwait(false), Is.EqualTo(Hex(
            $"C1 2F BF 04 07 02 02 {Text("First", 10)} 2D 00 36 000000 02010000 {Text("Second", 10)} 2E 01 35 000000 00000000")));
        var many = await ShowAsync([.. Enumerable.Repeat(("Name", (byte)45, IllusionTempleTeam.AlliedForces, (byte)0, 1), 13)]).ConfigureAwait(false);
        Assert.That((many.Length, many[6]), Is.EqualTo((247, 12)));

        Task<byte[]> ShowAsync((string, byte, IllusionTempleTeam, byte, int)[] players) => this.ShowOneAsync<IIllusionTempleScoreTableViewPlugIn>(x => x.ShowScoreTableAsync(7, 2, players));
    }

    /// <summary>The game with Doppelgangers. Places end at 23.</summary>
    [Test]
    public async Task DoppelgangerAsync()
    {
        foreach (var (state, expected) in new[] { (DoppelgangerState.Waiting, 0), (DoppelgangerState.Ready, 1), (DoppelgangerState.AfterStart, 2), (DoppelgangerState.Ended, 3) })
        {
            Assert.That(await ShowAsync(x => x.ShowStateAsync(state)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 05 BF 10 {expected:X2}")));
        }

        foreach (var (position, expected) in new[] { (-1, 0), (22, 22), (23, 23), (24, 23) })
        {
            Assert.That(await ShowAsync(x => x.ShowMonsterPositionAsync(position)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 05 BF 0F {expected:X2}")));
            Assert.That(await ShowAsync(x => x.ShowIceWalkerAsync(position)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 BF 11 00 {expected:X2}")));
        }

        Assert.That(await ShowAsync(x => x.HideIceWalkerAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 BF 11 01 00")));
        Assert.That(await ShowAsync(x => x.ShowIceWalkerCountdownAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 04 92 12")));
        Assert.That(await ShowAsync(x => x.ShowMonsterGoalAsync(1, 3)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 BF 14 03 01")));
        Assert.That(await ShowAsync(x => x.ShowMonsterGoalAsync(-1, 256)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 BF 14 FF 00")));
        foreach (var (result, expected) in new[] { (DoppelgangerResult.Success, 0), (DoppelgangerResult.Failed, 1), (DoppelgangerResult.MonstersReachedMagicCircle, 2) })
        {
            Assert.That(await ShowAsync(x => x.ShowResultAsync(result)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C BF 13 {expected:X2} 000000 00000000")));
        }

        Task<byte[]> ShowAsync(Func<IDoppelgangerEventViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    /// <summary>The players in the game with Doppelgangers.</summary>
    [Test]
    public async Task DoppelgangerPlayersAsync()
    {
        Assert.That(await ShowAsync((this.Player, 30)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0C BF 12 0201 01 00 0002 00 17")));
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (other, _) = await this.World.EnterAsync(this.World.Character(130, 140)).ConfigureAwait(false);
        this.Player.CurrentMap!.Definition.Number = 66;
        other.Id = 0x0102;
        Assert.That(await ShowAsync((this.Player, 4), (other, 5)).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 BF 12 0201 02 00 0002 42 04 0201 42 05")));
        var many = await ShowAsync([.. Enumerable.Repeat(((Player)this.Player, 1), 62)]).ConfigureAwait(false);
        Assert.That((many.Length, many[6]), Is.EqualTo((252, 61)));

        Task<byte[]> ShowAsync(params (Player, int)[] players) => this.ShowOneAsync<IDoppelgangerEventViewPlugIn>(x => x.ShowPlayInfoAsync(Remaining, players));
    }

    /// <summary>The fortress of the Imperial Guardian. The client counts the zones from 1.</summary>
    [Test]
    public async Task ImperialGuardianAsync()
    {
        foreach (var (result, i) in new[] { ImperialGuardianEnterResult.Success, ImperialGuardianEnterResult.NotOpen, ImperialGuardianEnterResult.MissingTicket, ImperialGuardianEnterResult.Full, ImperialGuardianEnterResult.ZoneTimeRemaining, ImperialGuardianEnterResult.PartyRequired, ImperialGuardianEnterResult.CharacterLevelTooLow }.Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowEnterResultAsync(result, 7, 2, ImperialGuardianWeather.Sun, TimeSpan.FromMilliseconds(258))).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C F7 02 {i:X2} 07 03 00 02010000")));
        }

        foreach (var (weather, i) in new[] { ImperialGuardianWeather.Sun, ImperialGuardianWeather.Rain, ImperialGuardianWeather.Fog, ImperialGuardianWeather.Storm }.Select((x, i) => (x, i)))
        {
            Assert.That((await ShowAsync(x => x.ShowEnterResultAsync(default, 1, 0, weather, default)).ConfigureAwait(false))[4..8], Is.EqualTo(Hex($"00 01 01 {i:X2}")));
        }

        foreach (var (type, i) in new[] { ImperialGuardianTimerType.LootTime, ImperialGuardianTimerType.Standby, ImperialGuardianTimerType.TimeAttack }.Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowTimerAsync(type, TimeSpan.FromMilliseconds(258), 256)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 10 F7 04 {i:X2} 000000 02010000 FF 000000")));
        }

        Assert.That((await ShowAsync(x => x.ShowTimerAsync(default, TimeSpan.FromSeconds(-1), 3)).ConfigureAwait(false))[8..13], Is.EqualTo(Hex("00000000 03")));
        foreach (var (result, i) in new[] { ImperialGuardianResult.Failed, ImperialGuardianResult.ZoneCleared, ImperialGuardianResult.Success }.Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowResultAsync(result, 258)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C F7 06 {i:X2} 000000 02010000")));
        }

        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (other, _) = await this.World.EnterAsync(this.World.Character(130, 140)).ConfigureAwait(false);
        other.Id = 0x0304;
        Assert.That(await ShowAsync(x => x.ShowMonsterSkillAsync(other, this.Player, 257)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A 69 0101 00 0403 0002")));

        Task<byte[]> ShowAsync(Func<IImperialGuardianViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    /// <summary>The event in Kanturu.</summary>
    [Test]
    public async Task KanturuAsync()
    {
        foreach (var (state, i) in new[] { KanturuState.None, KanturuState.Standby, KanturuState.MayaBattle, KanturuState.NightmareBattle, KanturuState.Tower, KanturuState.End }.Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowStateInfoAsync(state, 9, true, 256, Remaining)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C D1 00 {i:X2} 09 01 FF 02010000")));
            Assert.That(await ShowAsync(x => x.ShowStateChangeAsync(state, 9)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 D1 03 {i:X2} 09")));
        }

        Assert.That((await ShowAsync(x => x.ShowStateInfoAsync(default, 9, false, 3, TimeSpan.FromDays(1))).ConfigureAwait(false))[6..], Is.EqualTo(Hex("00 03 80510100")));
        Assert.That(await ShowAsync(x => x.ShowEnterResultAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D1 01 01")));
        Assert.That(await ShowAsync(x => x.ShowEnterResultAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D1 01 00")));
        Assert.That(await ShowAsync(x => x.ShowBattleResultAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D1 04 01")));
        Assert.That(await ShowAsync(x => x.ShowBattleResultAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D1 04 00")));
        Assert.That(await ShowAsync(x => x.ShowTimeLimitAsync(TimeSpan.FromMilliseconds(258))).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 D1 05 02010000")));
        Assert.That(await ShowAsync(x => x.ShowMonsterUserCountAsync(256, 7)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 D1 07 FF 07")));
        Assert.That(await ShowAsync(x => x.ShowMayaWideAreaAttackAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 D1 06 00 00 00")));
        Assert.That(await ShowAsync(x => x.ShowMayaWideAreaAttackAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 D1 06 00 00 01")));

        Task<byte[]> ShowAsync(Func<IKanturuEventViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    private static string Text(string text, int length) => Convert.ToHexString([.. System.Text.Encoding.UTF8.GetBytes(text), .. new byte[length - text.Length]]);
}
