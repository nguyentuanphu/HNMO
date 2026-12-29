// <copyright file="SpeedHackDetectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.ComponentModel;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SpeedChecks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Tests.Offline;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the checks which find players who are too fast.</summary>
[TestFixture]
internal sealed class SpeedHackDetectTests : OfflineTestBase
{
    private static readonly string Warning = $"BlueNormal: {PlayerMessage.SpeedHackWarning}";

    private SpeedHackDetectPlugIn _plugIn = null!;
    private SpeedHackDetectConfiguration _settings = null!;

    /// <summary>Switches the checks on.</summary>
    [SetUp]
    public void SetUpPlugIn()
    {
        this._plugIn = new();
        this._settings = (SpeedHackDetectConfiguration)this._plugIn.CreateDefaultConfig();
        this._plugIn.Configuration = this._settings;
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackSpeedCheckPlugIn>(this._plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IWalkRequestValidationPlugIn>(this._plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPingCheckPlugIn>(this._plugIn);
        this.Views.TakeLog();
    }

    /// <summary>What is found is logged, but nothing may fail.</summary>
    [TearDown]
    public void ForgetFindings() => this.World.Logger.Errors.RemoveAll(x => x is null);

    /// <summary>Other plug-ins can look for cheats as well: what they notice refuses an attack, but only what they reject refuses a walk.</summary>
    /// <param name="severity">What the plug-in says.</param>
    /// <param name="canAttack">Whether the player attacks.</param>
    /// <param name="canWalk">Whether the player walks.</param>
    /// <returns>The task.</returns>
    [TestCase(SpeedHackViolationSeverity.None, true, true)]
    [TestCase(SpeedHackViolationSeverity.Soft, false, true)]
    [TestCase(SpeedHackViolationSeverity.Reject, false, false)]
    public async Task OtherChecksAsync(SpeedHackViolationSeverity severity, bool canAttack, bool canWalk)
    {
        var check = new CheatCheck { Severity = severity };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ISpeedHackCheatCheckPlugIn>(check);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        var health = target.CurrentHealth;
        this.Views.TakeLog();
        await new HitAction().HitAsync(this.Player, target, 1, Direction.East).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Length > 0 || target.CurrentHealth < health, Is.EqualTo(canAttack));
        var from = this.Player.Position;
        var to = new Point((byte)(from.X + 1), from.Y);
        await this.Player.WalkToAsync(to, new[] { new WalkingStep(from, to, Direction.East) }).ConfigureAwait(false);
        Assert.That(this.Player.IsWalking, Is.EqualTo(canWalk));
        Assert.That(check.Log, Is.EqualTo(canWalk ? new[] { "attack", "walk 1" } : ["attack", "walk 1", "reset"]));
        Assert.That(this.World.Logger.Messages.Count(x => x.Contains("A check has noticed that the player is too fast:", StringComparison.Ordinal)), Is.EqualTo(severity == SpeedHackViolationSeverity.None ? 0 : 2));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>The usual settings.</summary>
    [Test]
    public void Defaults()
    {
        var x = this._settings;
        Assert.That((x.AutoBan, x.DisconnectOnViolation, x.ObserveOnly, x.EnforceWalkSpeed, x.AttackSpeedProfiles.Count), Is.EqualTo((false, false, false, false, 0)));
        Assert.That(
            new double[]
            {
                x.MaxWarnings, x.AlertDebounceSeconds, x.WarningHistoryHours, x.WalkSpeedWindowSeconds, x.WalkSpeedToleranceMs, x.MaxAllowedWalkStartOffset,
                x.SkillHitAreaRangeSlack, x.SkillHitCounterReplayWindowMs, x.SkillHitMaxAreaToHitDelaySeconds, x.ViolationScoreRejectThreshold, x.ViolationScoreHalfLifeMinutes, x.MaxAttackTokens,
                x.AttackSpeedBaseDelayMs, x.AttackSpeedScalingFactor, x.AttackSpeedMinIntervalMs, x.MagicSpeedBaseDelayMs, x.MagicSpeedScalingFactor, x.MagicSpeedMinIntervalMs,
                x.PingClockToleranceMs, x.PingAttackSpeedTolerance,
            },
            Is.EqualTo(new[] { 3, 5, 1, 15, 2000, 5, 2, 1000, 10, 6, 5, 5, 450, 1.2, 60, 450, 1.2, 60, 3000, 20 }));
    }

    /// <summary>SH-WALK-01: what steps cost.</summary>
    [Test]
    public void WalkCosts()
    {
        Assert.That(WalkSpeed.GetCost(300, 1), Is.EqualTo(250));
        Assert.That(WalkSpeed.GetCost(300 * Math.Sqrt(2), Math.Sqrt(2)), Is.EqualTo(353.5533905932738).Within(1e-9));
        Assert.That(WalkSpeed.GetCost(60, 1), Is.EqualTo(50));
        Assert.That(WalkSpeed.GetCost(30, 1), Is.EqualTo(30));
        Assert.That(WalkSpeed.GetBudget(this._settings, 300, 1), Is.EqualTo(17000));
        Assert.That(WalkSpeed.GetBudget(this._settings, 300 * Math.Sqrt(2), Math.Sqrt(2)), Is.EqualTo(17000).Within(1e-9));
        Assert.That(WalkSpeed.GetBudget(this._settings, 150, 1), Is.EqualTo(16000));
        Assert.That(WalkSpeed.GetWeight(18700, 17000), Is.EqualTo(1.1).Within(1e-9));
        (this._settings.WalkSpeedWindowSeconds, this._settings.WalkSpeedToleranceMs) = (0, -5);
        Assert.That(WalkSpeed.GetBudget(this._settings, 300, 1), Is.EqualTo(15000));
        this._settings.WalkSpeedWindowSeconds = 1;
        Assert.That(WalkSpeed.GetBudget(this._settings, 300, 1), Is.EqualTo(1000));
    }

    /// <summary>Steps count for the whole measured time. Those which come at nearly the same time count as one.</summary>
    [Test]
    public void WalkWindow()
    {
        var window = new WalkSpeedWindow();
        var start = DateTime.UnixEpoch;
        double Add(int milliseconds) => window.Add(start.AddMilliseconds(milliseconds), 100, 1000);
        Assert.That(new[] { Add(0), Add(50), Add(101), Add(1000), Add(1001), Add(1102) }, Is.EqualTo(new[] { 100, 200, 300, 400, 300, 300 }));
        window.Clear();
        Assert.That(new[] { Add(0), Add(51), Add(1001) }, Is.EqualTo(new[] { 100, 200, 200 }), "51 milliseconds are too long to count as one.");
        window.Clear();
        Assert.That(Add(1102), Is.EqualTo(100));
    }

    /// <summary>SH-ATK-01: the shortest time between two attacks.</summary>
    /// <param name="speed">The speed.</param>
    /// <param name="minimum">The shortest time of the settings.</param>
    /// <param name="expected">The time.</param>
    [TestCase(100, 60, 330)]
    [TestCase(400, 60, 60)]
    [TestCase(400, 0, 1)]
    public void AttackInterval(int speed, int minimum, int expected) => Assert.That(AttackTokens.GetInterval(450, speed, 1.2, minimum), Is.EqualTo(expected));

    /// <summary>SH-PING-01: the clock of the client begins again after its highest number.</summary>
    [Test]
    public void Clocks()
    {
        Assert.That(ClientClock.Compare(4294957296, 10000, 20000, 3000), Is.EqualTo((20000u, false, false)));
        Assert.That(ClientClock.Compare(4294957296, 30000, 20000, 3000), Is.EqualTo((40000u, false, true)));
        Assert.That(ClientClock.Compare(0, 4_000_000, 20000, 3000), Is.EqualTo((4_000_000u, true, false)));
        Assert.That(ClientClock.Compare(0, 3_600_000, 20000, 3000), Is.EqualTo((3_600_000u, false, true)));
        Assert.That(ClientClock.Compare(0, 23_000, 20000, 3000).IsAhead, Is.False);
        Assert.That(ClientClock.Compare(0, 20_000, 20000, -5).IsAhead, Is.False);
        Assert.That(ClientClock.Compare(0, 20_001, 20000, -5).IsAhead, Is.True);
    }

    /// <summary>SH-POL-01: half of the score is gone after five minutes.</summary>
    [Test]
    public void Scores()
    {
        Assert.That(SpeedScore.Decay(8, TimeSpan.FromMinutes(5), 5), Is.EqualTo(4));
        Assert.That(SpeedScore.Decay(8, TimeSpan.FromMinutes(5), 0), Is.EqualTo(8));
        Assert.That(SpeedScore.Decay(8, TimeSpan.FromMinutes(1), 1), Is.EqualTo(4));
        var score = new SpeedScore();
        var now = DateTime.UnixEpoch;
        Assert.That(score.Add(this._settings, now, 5), Is.EqualTo(SpeedHackViolationSeverity.Soft));
        Assert.That(score.Add(this._settings, now, 1), Is.EqualTo(SpeedHackViolationSeverity.Reject));
        Assert.That(score.Add(this._settings, now.AddMinutes(5), 2.9), Is.EqualTo(SpeedHackViolationSeverity.Soft));
        Assert.That(score.Add(this._settings, now.AddMinutes(5), 0.1), Is.EqualTo(SpeedHackViolationSeverity.Reject));
    }

    /// <summary>A warning doesn't count just after another one, and is forgotten after an hour.</summary>
    [Test]
    public void Warnings()
    {
        var score = new SpeedScore();
        int? Add(double seconds) => score.AddWarning(this._settings, DateTime.UnixEpoch.AddSeconds(seconds));
        Assert.That(new[] { Add(0), Add(4.9), Add(5), Add(9.9), Add(3600), Add(3605.5) }, Is.EqualTo(new int?[] { 1, null, 2, null, 3, 2 }));
    }

    /// <summary>SH-POL-01: what follows a warning.</summary>
    /// <param name="warnings">The number of warnings.</param>
    /// <param name="flags">The settings: ban, disconnect, only observe, and a game master.</param>
    /// <param name="isWarned">Whether the player is told.</param>
    /// <param name="isDisconnected">Whether it's disconnected.</param>
    /// <param name="isBanned">Whether it's banned.</param>
    [TestCase(3, "bd", true, false, false)]
    [TestCase(4, "bd", false, true, true)]
    [TestCase(4, "b", false, false, true)]
    [TestCase(4, "d", false, true, false)]
    [TestCase(4, "", true, false, false)]
    [TestCase(4, "bdg", false, false, false)]
    [TestCase(1, "g", false, false, false)]
    [TestCase(4, "bdo", false, false, false)]
    public void Sanctions(int warnings, string flags, bool isWarned, bool isDisconnected, bool isBanned)
    {
        (this._settings.AutoBan, this._settings.DisconnectOnViolation, this._settings.ObserveOnly) = (flags.Contains('b'), flags.Contains('d'), flags.Contains('o'));
        Assert.That(SpeedSanction.Decide(this._settings, warnings, !flags.Contains('g')), Is.EqualTo(new SpeedSanction(isWarned, isDisconnected, isBanned)));
    }

    /// <summary>Five attacks can come at once, and then one after each interval.</summary>
    /// <param name="isObserved">Whether everything is only logged.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AttacksAsync(bool isObserved)
    {
        this._settings.ObserveOnly = isObserved;
        this.Player.Attributes![Stats.CurrentMana] = 100;
        this.Learn(1);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        Assert.That(await this.CountUsesAsync(target, 7).ConfigureAwait(false), Is.EqualTo(isObserved ? 7 : 5));
        if (isObserved)
        {
            return;
        }

        // What is refused costs nothing.
        Assert.That(this.Mana(), Is.EqualTo(50));
        this.World.Clock.Advance(449);
        Assert.That(await this.CountUsesAsync(target, 1).ConfigureAwait(false), Is.Zero);
        this.World.Clock.Advance(1);
        Assert.That(await this.CountUsesAsync(target, 2).ConfigureAwait(false), Is.EqualTo(1));
        this.World.Clock.Advance(3600_000);
        this.Player.Attributes![Stats.CurrentMana] = 100;
        Assert.That(await this.CountUsesAsync(target, 7).ConfigureAwait(false), Is.EqualTo(5));
    }

    /// <summary>All kinds of attacks take from the same tokens.</summary>
    /// <param name="kind">The attack which is refused.</param>
    /// <returns>The task.</returns>
    [TestCase("hit")]
    [TestCase("area")]
    [TestCase("rage")]
    public async Task KindsAsync(string kind)
    {
        this._settings.MaxAttackTokens = 1;
        this.Learn(1, SkillType.AreaSkillAutomaticHits);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        List<bool> results = [];
        for (var i = 0; i < 2; i++)
        {
            var mana = this.Mana();
            var health = target.CurrentHealth;
            this.Views.TakeLog();
            await (kind switch
            {
                "hit" => new HitAction().HitAsync(this.Player, target, 1, Direction.East),
                "area" => new AreaSkillAttackAction().AttackAsync(this.Player, 0, 1, new(101, 100), 0),
                _ => new RageSkillAttackAction().AttackAsync(this.Player, target.Id, 1),
            }).ConfigureAwait(false);
            results.Add(kind == "hit" ? this.Views.TakeLog().Length > 0 || target.CurrentHealth < health : this.Mana() < mana);
        }

        Assert.That(results, Is.EqualTo(new[] { true, false }));
    }

    /// <summary>Which speed counts for a skill: the one of its own settings, or of the skill which it replaces, or of its damage.</summary>
    /// <param name="skill">The skill: with its own settings, one which replaces it, magic, a curse, or another one.</param>
    /// <param name="expected">The time between two uses.</param>
    [TestCase("own", 800)]
    [TestCase("master", 800)]
    [TestCase("magic", 500)]
    [TestCase("curse", 500)]
    [TestCase("other", 330)]
    [TestCase("none", 330)]
    public void Profiles(string skill, int expected)
    {
        this.Add(Stats.AttackSpeed, 100 - this.Player.Attributes![Stats.AttackSpeed]);
        this.Add(Stats.MagicSpeed, 200 - this.Player.Attributes![Stats.MagicSpeed]);
        (this._settings.MagicSpeedBaseDelayMs, this._settings.MagicSpeedScalingFactor, this._settings.MagicSpeedMinIntervalMs) = (700, 1, 10);
        this._settings.AttackSpeedProfiles.Add(new() { SkillId = 5, SpeedSource = AttackSpeedSource.MagicSpeed, BaseDelayMs = 1200, ScalingFactor = 2, MinimumIntervalMs = 3 });
        var own = new Model.Skill { Number = 5, DamageType = DamageType.Physical };
        var used = skill switch
        {
            "own" => own,
            "master" => new Model.Skill { Number = 6, MasterDefinition = new Model.MasterSkillDefinition { ReplacedSkill = new Model.Skill { Number = 7, MasterDefinition = new Model.MasterSkillDefinition { ReplacedSkill = own } } } },
            "magic" => new Model.Skill { Number = 8, DamageType = DamageType.Wizardry },
            "curse" => new Model.Skill { Number = 8, DamageType = DamageType.Curse },
            "other" => new Model.Skill { Number = 8, DamageType = DamageType.Physical },
            _ => null,
        };
        Assert.That(AttackTokens.GetInterval(this._settings, this.Player, used), Is.EqualTo(expected).Within(0.001));
    }

    /// <summary>The usual values of a skill's own settings are those of all other attacks.</summary>
    [Test]
    public void ProfileDefaults()
    {
        var profile = new AttackSpeedProfile();
        Assert.That((profile.BaseDelayMs, profile.ScalingFactor, profile.MinimumIntervalMs), Is.EqualTo((450d, 1.2, 60d)));
    }

    /// <summary>A player who isn't in the world has no speed.</summary>
    [Test]
    public void NoAttributes()
    {
        var player = new Player(this.World, new PlayerViews());
        Assert.That(player.Attributes, Is.Null);
        Assert.That(AttackTokens.GetInterval(this._settings, player, null), Is.EqualTo(450));
    }

    /// <summary>The settings also count for a skill which replaces ten others in a row, but not for one more.</summary>
    /// <param name="replaced">How many it replaces.</param>
    /// <param name="expected">The time between two uses.</param>
    [TestCase(10, 5000)]
    [TestCase(11, 450)]
    public void LongChain(int replaced, int expected)
    {
        this.Add(Stats.AttackSpeed, -this.Player.Attributes![Stats.AttackSpeed]);
        this._settings.AttackSpeedProfiles.Add(new() { SkillId = 5, BaseDelayMs = 5000 });
        var skill = new Model.Skill { Number = 5, DamageType = DamageType.Physical };
        for (var i = 0; i < replaced; i++)
        {
            skill = new() { Number = (short)(100 + i), DamageType = DamageType.Physical, MasterDefinition = new Model.MasterSkillDefinition { ReplacedSkill = skill } };
        }

        Assert.That(AttackTokens.GetInterval(this._settings, this.Player, skill), Is.EqualTo(expected).Within(0.001));
    }

    /// <summary>A ban is stored at once.</summary>
    /// <param name="isBanned">Whether the account is banned.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task StoresBanAsync(bool isBanned)
    {
        (this._settings.EnforceWalkSpeed, this._settings.ViolationScoreRejectThreshold, this._settings.MaxWarnings, this._settings.AutoBan) = (true, 1, 0, isBanned);
        var context = DispatchProxy.Create<IPlayerContext, PlayerPersistenceTests.SavingContext>();
        var state = (PlayerPersistenceTests.SavingContext)(object)context;
        state.IsSaved = true;
        var provider = DispatchProxy.Create<IPersistenceContextProvider, PlayerPersistenceTests.OneContextProvider>();
        ((PlayerPersistenceTests.OneContextProvider)(object)provider).Context = context;
        this.World.PersistenceContextProvider = provider;
        var (player, _) = await this.EnterAsync("B", 90, 90).ConfigureAwait(false);
        await using (player.ConfigureAwait(false))
        {
            var before = state.Saves;
            this.Walk(69, player);
            Assert.That(() => (player.Account!.State, state.Saves > before), Is.EqualTo((isBanned ? AccountState.Banned : AccountState.Normal, isBanned)).After(isBanned ? 3000 : 50, 10));
        }
    }

    /// <summary>Walking too fast only counts, and is only logged, if the settings say so. A safe place, and a walk which was refused, begin anew.</summary>
    /// <param name="kind">What happens.</param>
    /// <param name="isWarned">Whether the player is warned.</param>
    /// <returns>The task.</returns>
    [TestCase("", true)]
    [TestCase("off", false)]
    [TestCase("less", false)]
    [TestCase("safe", false)]
    [TestCase("reset", false)]
    [TestCase("master", false)]
    [TestCase("threshold", false)]
    [TestCase("slow", false)]
    public async Task WalkAsync(string kind, bool isWarned)
    {
        this._settings.EnforceWalkSpeed = kind != "off";
        this._settings.ViolationScoreRejectThreshold = kind == "threshold" ? 1.02 : 1.01;
        this.Player.Account!.State = kind == "master" ? AccountState.GameMaster : AccountState.Normal;

        // 68 steps are just possible.
        this.Walk(40);
        this.World.FirstMap.Terrain.SafezoneMap[100, 100] = kind == "safe";
        if (kind == "safe")
        {
            this.Walk(1);
            this.World.FirstMap.Terrain.SafezoneMap[100, 100] = false;
        }
        else if (kind == "reset")
        {
            await this._plugIn.ResetMovementStateAsync(this.Player).ConfigureAwait(false);
        }
        else if (kind == "slow")
        {
            this.World.Clock.Advance(12_000);
        }

        this.Walk(28);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        this.Walk(kind == "less" ? 0 : 1);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(isWarned ? new[] { Warning } : []));
        Assert.That(this.World.Logger.Messages.Any(x => x.Contains("only 17000 ms", StringComparison.Ordinal)), Is.EqualTo(kind is "" or "master" or "threshold"));
    }

    /// <summary>After too many warnings the player has to leave, and can't come back.</summary>
    /// <param name="isBanned">Whether the account is banned.</param>
    /// <param name="isDisconnected">Whether the player is disconnected.</param>
    /// <returns>The task.</returns>
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task PunishAsync(bool isBanned, bool isDisconnected)
    {
        (this._settings.EnforceWalkSpeed, this._settings.ViolationScoreRejectThreshold, this._settings.MaxWarnings) = (true, 1, 1);
        (this._settings.AutoBan, this._settings.DisconnectOnViolation) = (isBanned, isDisconnected);
        var account = this.Player.Account!;
        this.Walk(69);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { Warning }));
        this.Walk(69);
        Assert.That((this.Views.TakeLog().Length, account.State), Is.EqualTo((0, AccountState.Normal)));
        this.World.Clock.Advance(5000);
        this.Walk(69);
        await Task.Yield();
        Assert.That(() => (account.State, this.Player.PlayerState.CurrentState.IsDisconnectedOrFinished()), Is.EqualTo((isBanned ? AccountState.Banned : AccountState.Normal, isDisconnected)).After(3000, 10));
        Assert.That(this.Views.TakeLog(), Has.None.EqualTo(Warning));
    }

    /// <summary>A walk which begins too far away raises the score, and is refused when it's too high.</summary>
    /// <param name="offset">How many tiles.</param>
    /// <param name="threshold">The highest score.</param>
    /// <param name="isObserved">Whether everything is only logged.</param>
    /// <param name="isRefused">Whether the walk is refused.</param>
    /// <returns>The task.</returns>
    [TestCase(5, 1, false, false)]
    [TestCase(10, 2, false, true)]
    [TestCase(10, 2.1, false, false)]
    [TestCase(10, 2, true, false)]
    public async Task StartAsync(int offset, double threshold, bool isObserved, bool isRefused)
    {
        (this._settings.ViolationScoreRejectThreshold, this._settings.ObserveOnly) = (threshold, isObserved);
        var from = new Point((byte)(100 + offset), 100);
        var args = new CancelEventArgs();
        await this._plugIn.ValidateWalkRequestAsync(this.Player, from, default, args).ConfigureAwait(false);
        await this._plugIn.ValidateWalkRequestAsync(this.Player, from, new WalkingStep[] { new(from, from, Direction.East) }, args).ConfigureAwait(false);
        Assert.That(args.Cancel, Is.EqualTo(isRefused));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(isRefused ? new[] { Warning } : []));

        // Just after a warning there is no other one, but the walk is still refused.
        args = new();
        await this._plugIn.ValidateWalkRequestAsync(this.Player, from, new WalkingStep[] { new(from, from, Direction.East) }, args).ConfigureAwait(false);
        Assert.That(args.Cancel, Is.EqualTo(offset > 5 && !isObserved));
    }

    /// <summary>What a client reports is only logged.</summary>
    /// <param name="ticks">The time of the client at the second report.</param>
    /// <param name="speed">The speed which it reports.</param>
    /// <param name="expected">What is logged.</param>
    /// <returns>The task.</returns>
    [TestCase(23_000u, 20, "")]
    [TestCase(23_001u, 20, "clock")]
    [TestCase(1000u, 21, "speed speed")]
    public async Task ReportsAsync(uint ticks, int speed, string expected)
    {
        this.Add(Stats.AttackSpeed, -this.Player.Attributes![Stats.AttackSpeed]);
        this.Views.TakeLog();
        await new PingAction().PingAsync(this.Player, 0, (ushort)speed).ConfigureAwait(false);
        this.World.Clock.Advance(20_000);
        await new PingAction().PingAsync(this.Player, ticks, (ushort)speed).ConfigureAwait(false);
        var logged = this.World.Logger.Messages
            .Select(x => x.Contains("runs too fast", StringComparison.Ordinal) ? "clock" : x.Contains("reports an attack speed", StringComparison.Ordinal) ? "speed" : null)
            .Where(x => x is not null);
        Assert.That(string.Join(' ', logged), Is.EqualTo(expected));
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>Whoever plays without a client is never checked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineAsync()
    {
        (this._settings.EnforceWalkSpeed, this._settings.ViolationScoreRejectThreshold, this._settings.MaxAttackTokens) = (true, 1, 1);
        this.World.Logger.Messages.Clear();
        this.Walk(200, this.Offline);
        var args = new CancelEventArgs();
        for (var i = 0; i < 3; i++)
        {
            await this._plugIn.AttackCheatCheckAsync(this.Offline, null, args).ConfigureAwait(false);
        }

        await this._plugIn.ValidateWalkRequestAsync(this.Offline, default, new WalkingStep[] { new(default, default, Direction.East) }, args).ConfigureAwait(false);
        await this._plugIn.PingCheatCheckAsync(this.Offline, 0, 60_000).ConfigureAwait(false);
        await this._plugIn.ResetMovementStateAsync(this.Offline).ConfigureAwait(false);
        Assert.That((args.Cancel, this.World.Logger.Messages.Count), Is.EqualTo((false, 0)));
    }

    /// <summary>The settings also count for the targets which clients name.</summary>
    [Test]
    public void SkillHits()
    {
        (this._settings.SkillHitAreaRangeSlack, this._settings.SkillHitCounterReplayWindowMs, this._settings.SkillHitMaxAreaToHitDelaySeconds) = (4, 0, 3);
        var validator = this.Player.SkillHitValidator;
        validator.RegisterArea(9, new(100, 100), 1);
        Assert.That((validator.IsTargetInArea(9, new(105, 100), 0), validator.IsTargetInArea(9, new(106, 100), 0)), Is.EqualTo((true, false)));
        Assert.That((validator.IsHitCounterValid(9, 1, 7), validator.IsHitCounterValid(9, 1, 7)), Is.EqualTo((true, true)));
        this.World.Clock.Advance(3000);
        Assert.That(validator.IsTargetInArea(9, new(100, 100), 0), Is.True);
        this.World.Clock.Advance(1);
        Assert.That(validator.IsTargetInArea(9, new(100, 100), 0), Is.False);
        this._settings.SkillHitMaxAreaToHitDelaySeconds = 0;
        this.World.Clock.Advance(3600_000);
        Assert.That(validator.IsTargetInArea(9, new(100, 100), 0), Is.True);
    }

    private void Walk(int steps, Player? player = null)
    {
        for (var i = 0; i < steps; i++)
        {
            this._plugIn.WalkStepPerformed(player ?? this.Player, new(new(100, 100), new(101, 100), Direction.East), TimeSpan.FromMilliseconds(300));
            this.World.Clock.Advance(60);
        }
    }

    private async Task<int> CountUsesAsync(IAttackable target, int times)
    {
        var count = 0;
        for (var i = 0; i < times; i++)
        {
            count += (await this.UseAsync(target, 1).ConfigureAwait(false)).Length;
        }

        return count;
    }

    [System.Runtime.InteropServices.Guid("0F6A2C1D-8B47-4E35-9C60-5D1E7A3B8F24")]
    private sealed class CheatCheck : ISpeedHackCheatCheckPlugIn
    {
        public SpeedHackViolationSeverity Severity { get; init; }

        public List<string> Log { get; } = [];

        public ValueTask WalkCheatCheckAsync(Player player, ReadOnlyMemory<WalkingStep> steps, SpeedHackCheckEventArgs eventArgs) => this.Answer($"walk {steps.Length}", eventArgs);

        public ValueTask AttackCheatCheckAsync(Player player, SpeedHackCheckEventArgs eventArgs) => this.Answer("attack", eventArgs);

        public ValueTask ResetMovementStateAsync(Player player)
        {
            this.Log.Add("reset");
            return default;
        }

        private ValueTask Answer(string what, SpeedHackCheckEventArgs args)
        {
            this.Log.Add(what);
            args.Severity = this.Severity;
            return default;
        }
    }
}
