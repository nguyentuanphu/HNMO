// <copyright file="MuHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.MuHelpers;

using System.Globalization;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the helper of the client.</summary>
[TestFixture]
internal class MuHelperTests
{
    private static readonly int[] Stages = [20, 50, 80, 100, 120];

    private readonly ChangeMuHelperStateAction _action = new();
    private PlayerWorld _world = null!;
    private MuHelperConfiguration _settings = null!;
    private Player _player = null!;
    private PlayerViews _views = null!;

    [SetUp]
    public void SetUp()
    {
        this._world = new();
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MuHelperFeaturePlugIn>();
        this._settings = new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()!.Configuration!;
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        if (this._player is not null)
        {
            await this._player.DisposeAsync().ConfigureAwait(false);
            Assert.That(this._player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
        }

        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(2000, 5));
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>The numbers and the defaults are fixed.</summary>
    [Test]
    public void Contract()
    {
        Assert.That(((byte)MuHelperStatus.Enabled, (byte)MuHelperStatus.Disabled), Is.EqualTo(((byte)0, (byte)1)));
        Assert.That(typeof(MuHelperFeaturePlugIn).GUID, Is.EqualTo(Guid.Parse("E90A72C3-0459-4323-B6D3-171F88D35542")));
        foreach (var settings in new[] { this._settings, (MuHelperConfiguration)new MuHelperFeaturePlugIn().CreateDefaultConfig() })
        {
            Assert.That(settings.CostPerStage, Is.EqualTo(Stages));
            Assert.That((settings.PayInterval, settings.StageInterval), Is.EqualTo((TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(200))));
            Assert.That((settings.Enabled, settings.MinLevel, settings.VipMinLevel, settings.MaxLevel), Is.EqualTo((true, 80, 1, 400)));
        }
    }

    /// <summary>A VIP never needs a higher level than others (MUH-ELIG-003, and the levels of MUH-ELIG-001 and 002).</summary>
    /// <param name="minimum">The usual level.</param>
    /// <param name="vipMinimum">The level for a VIP.</param>
    /// <param name="isVip">Whether it's a VIP.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(10, 50, true, 10)]
    [TestCase(80, 1, true, 1)]
    [TestCase(80, 1, false, 80)]
    public void MinimumLevel(int minimum, int vipMinimum, bool isVip, int expected)
        => Assert.That(new MuHelperConfiguration { MinLevel = minimum, VipMinLevel = vipMinimum }.GetMinimumLevel(isVip), Is.EqualTo(expected));

    /// <summary>The price follows the time since the start and all levels (MUH-COST-001 to 006).</summary>
    /// <param name="seconds">The time since the start.</param>
    /// <param name="level">The level.</param>
    /// <param name="masterLevel">The master level.</param>
    /// <param name="expected">The expected price.</param>
    /// <param name="stageMinutes">The length of a stage.</param>
    /// <param name="stages">The price of each stage.</param>
    [TestCase(0, 150, 0, 3000)]
    [TestCase(11999, 200, 0, 4000)]
    [TestCase(12000, 200, 0, 10000)]
    [TestCase(39000, 400, 120, 52000)]
    [TestCase(150000, 400, 200, 72000)]
    [TestCase(-300, 100, 0, 2000)]
    [TestCase(0, 300, 0, 0, 200, new int[0])]
    [TestCase(0, 300, 0, 0, 0, new[] { 20, 50 })]
    [TestCase(0, 300, 0, 0, 200, new[] { 0 })]
    public async Task CostAsync(int seconds, int level, int masterLevel, int expected, int stageMinutes = 200, int[]? stages = null)
    {
        await this.EnterAsync(level, masterLevel: masterLevel).ConfigureAwait(false);
        (this._settings.CostPerStage, this._settings.StageInterval) = (stages ?? Stages, TimeSpan.FromMinutes(stageMinutes));
        Assert.That(MuHelperZenCostCalculator.Calculate(this._player, this._settings, this._world.Clock.UtcNow.AddSeconds(-seconds)), Is.EqualTo(expected));
    }

    /// <summary>Without a character nothing costs anything.</summary>
    [Test]
    public async Task CostWithoutCharacterAsync()
    {
        (this._player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        Assert.That(MuHelperZenCostCalculator.Calculate(this._player, this._settings, this._world.Clock.UtcNow), Is.Zero);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That(this._player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
    }

    /// <summary>Who may start it pays at once. The others are told why not (MUH-ELIG-001, 002, 004 and 005, and the limits).</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="level">The level.</param>
    /// <param name="isVip">Whether it's a VIP.</param>
    /// <param name="money">The money.</param>
    /// <param name="cost">What it pays.</param>
    /// <param name="text">What it's told instead.</param>
    [TestCase(RealmKind.SeasonSix, 79, false, 100000, 0, "The helper works from level 80.")]
    [TestCase(RealmKind.SeasonNine, 1, true, 500, 20, null)]
    [TestCase(RealmKind.Classic, 200, true, 1000000, 0, "The helper is switched off on this server.")]
    [TestCase(RealmKind.SeasonSix, 80, false, 1600, 1600, null)]
    [TestCase(RealmKind.Arena, 400, false, 8000, 8000, null)]
    [TestCase(RealmKind.Arena, 401, false, 10000, 0, "The helper only works up to level 400.")]
    [TestCase(RealmKind.SeasonNine, 80, false, 1599, 0, "You need 1600 Zen for the helper.")]
    public async Task StartAsync(RealmKind realm, int level, bool isVip, int money, int cost, string? text)
    {
        this._world.Realm = realm;
        if (realm == RealmKind.Classic)
        {
            // It comes from the data of the realm.
            (this._settings.Enabled, this._settings.MaxLevel) = (false, 350);
        }

        await this.EnterAsync(level, isVip, money: money).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That((this._player.MuHelper.Status, this._player.Money), Is.EqualTo((text is null ? MuHelperStatus.Enabled : MuHelperStatus.Disabled, money - cost)));
        Assert.That(this._player.Attributes![Stats.IsMuHelperActive], Is.EqualTo(text is null ? 1 : 0));
        this.AssertViews(text ?? $"helper on {cost}");
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Disabled).ConfigureAwait(false);
        Assert.That(this._player.Attributes[Stats.IsMuHelperActive], Is.Zero);
    }

    /// <summary>If the data of Classic switches it on, its highest level is 350.</summary>
    /// <param name="level">The level.</param>
    /// <param name="isStarted">Whether it starts.</param>
    [TestCase(350, true)]
    [TestCase(351, false)]
    public async Task ClassicMaximumAsync(int level, bool isStarted)
    {
        (this._world.Realm, this._settings.MaxLevel) = (RealmKind.Classic, 350);
        await this.EnterAsync(level).ConfigureAwait(false);
        Assert.That(await this._player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.EqualTo(isStarted));
        this.AssertViews(isStarted ? "helper on 7000" : "The helper only works up to level 350.");
    }

    /// <summary>It only starts for somebody who lives outside of the safe zone and does nothing else (MUH-ELIG-005).</summary>
    /// <param name="reason">The reason.</param>
    [Test]
    public async Task NotNowAsync([Values("safe", "dead", "dialog", "map")] string reason)
    {
        await this.EnterAsync(200, x: reason == "safe" ? (byte)5 : (byte)100).ConfigureAwait(false);
        switch (reason)
        {
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "dialog":
                await this._player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
                break;
            case "map":
                await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
                break;
        }

        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That((this._player.MuHelper.Status, this._player.Money), Is.EqualTo((MuHelperStatus.Disabled, 100000)));
        this.AssertViews("The helper can't take this status now: Enabled");
        if (reason == "dead")
        {
            this._world.Clock.Advance(5000);
            Assert.That(() => this._player.IsAlive, Is.True.After(2000, 5));
        }
    }

    /// <summary>An unknown status is refused, and a switched off feature says so for each status, in both languages.</summary>
    /// <param name="isEnabled">Whether the feature is switched on.</param>
    /// <param name="status">The status.</param>
    /// <param name="text">The text.</param>
    /// <param name="vietnamese">The same in Vietnamese.</param>
    [TestCase(true, 2, "The helper can't take this status now: 2", "Hiện trợ thủ không thể chuyển sang trạng thái này: 2")]
    [TestCase(false, 0, "The helper is switched off on this server.", "Trợ thủ đã bị tắt trên máy chủ này.")]
    [TestCase(false, 1, "The helper is switched off on this server.", "Trợ thủ đã bị tắt trên máy chủ này.")]
    [TestCase(false, 2, "The helper is switched off on this server.", "Trợ thủ đã bị tắt trên máy chủ này.")]
    public async Task RefusedStatusAsync(bool isEnabled, byte status, string text, string vietnamese)
    {
        this._settings.Enabled = isEnabled;
        await this.EnterAsync(200).ConfigureAwait(false);
        foreach (var (culture, expected) in new[] { ("en", text), ("vi", vietnamese) })
        {
            PlayerMessage.Culture = CultureInfo.GetCultureInfo(culture);
            try
            {
                await this._action.ChangeHelperStateAsync(this._player, (MuHelperStatus)status).ConfigureAwait(false);
            }
            finally
            {
                PlayerMessage.Culture = null;
            }

            this.AssertViews(expected);
        }

        // The helper itself looks at it, too.
        Assert.That(await this._player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.EqualTo(isEnabled));
    }

    /// <summary>Without the plug-in, or without its settings, it's switched off.</summary>
    /// <param name="hasPlugIn">Whether there is the plug-in.</param>
    [Test]
    public async Task NoSettingsAsync([Values] bool hasPlugIn)
    {
        if (hasPlugIn)
        {
            new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()!.Configuration = null;
        }
        else
        {
            this._world = new();
        }

        await this.EnterAsync(200).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        this.AssertViews("The helper is switched off on this server.");
        Assert.That(await this._player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);
        this.AssertViews("The helper is switched off on this server.");
    }

    /// <summary>A price below nothing gives no money, and without an interval it doesn't start.</summary>
    [Test]
    public async Task StrangeSettingsAsync()
    {
        await this.EnterAsync(200).ConfigureAwait(false);
        this._settings.CostPerStage = [-20];
        this._settings.PayInterval = TimeSpan.Zero;
        Assert.That(await this._player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);
        this.AssertViews("The helper is switched off on this server.");
        this._settings.PayInterval = TimeSpan.FromMinutes(1);
        Assert.That(await this._player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        this.AssertViews("helper on 0");
        Assert.That(this._player.Money, Is.EqualTo(100000));
    }

    /// <summary>Each interval costs again, by the stage of its time. After the stop nothing does.</summary>
    [Test]
    public async Task PayAsync()
    {
        this._settings.StageInterval = TimeSpan.FromMinutes(10);
        await this.EnterAsync(100).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        this.AssertViews("helper on 2000");
        this._world.Clock.Advance(299_999);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(this._player.Money, Is.EqualTo(98000));
        this._world.Clock.Advance(1);
        this.AssertViews("helper costs 2000");
        this.AdvanceInterval();
        this.AssertViews("helper costs 5000");
        Assert.That((this._player.Money, this._player.MuHelper.LastPayment), Is.EqualTo((91000, 5000)));
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        this.AssertViews("The helper is already running.");
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Disabled).ConfigureAwait(false);
        this.AssertViews("helper off");
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Disabled).ConfigureAwait(false);
        this._world.Clock.Advance(600_000);
        await Task.Delay(30).ConfigureAwait(false);
        this.AssertViews();
        Assert.That((this._player.Money, this._player.MuHelper.Status), Is.EqualTo((91000, MuHelperStatus.Disabled)));

        // The stages begin anew.
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        this.AdvanceInterval();
        this.AssertViews("helper on 2000", "helper costs 2000");
    }

    /// <summary>Whoever can't pay any more loses nothing, but the helper stops.</summary>
    [Test]
    public async Task NoMoneyLeftAsync()
    {
        await this.EnterAsync(100, money: 3999).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        this.AdvanceInterval();
        this.AssertViews("helper on 2000", "helper off");
        Assert.That((this._player.Money, this._player.MuHelper.Status), Is.EqualTo((1999, MuHelperStatus.Disabled)));
    }

    /// <summary>As before, a free helper stops after the first interval (MUH-COST-006).</summary>
    [Test]
    public async Task FreeAsync()
    {
        this._settings.CostPerStage = [0];
        await this.EnterAsync(100, money: 0).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        this.AssertViews("helper on 0");
        this.AdvanceInterval();
        this.AssertViews("helper off");
    }

    /// <summary>The helper ends with the life and with the map. It can start again on the next one.</summary>
    [Test]
    public async Task EndsAsync()
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        Assert.That(this._player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
        await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        this.AssertViews("helper on 2000");
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        await this.KillAsync().ConfigureAwait(false);
        Assert.That(this._player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
        this.AssertViews("helper on 2000", "helper off");
        this._world.Clock.Advance(5000);
        Assert.That(() => this._player.IsAlive && this._player.PlayerState.CurrentState == PlayerState.EnteredWorld, Is.True.After(2000, 5));
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That(this._player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Enabled));
        await this._player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(this._player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
        this.AssertViews("helper on 2000", "helper off");
    }

    /// <summary>A walk into the safe zone of the same map doesn't end it.</summary>
    [Test]
    public async Task WalksIntoSafezoneAsync()
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        await this._player.MoveAsync(new(5, 100)).ConfigureAwait(false);
        Assert.That((this._player.IsInSafezone, this._player.MuHelper.Status), Is.EqualTo((true, MuHelperStatus.Enabled)));
    }

    /// <summary>If the player dies or goes away just at the start, the helper ends at once.</summary>
    /// <param name="how">What happens.</param>
    [Test]
    public async Task EndsDuringTheStartAsync([Values("dies", "warps", "leaves")] string how)
    {
        await this.EnterAsync(100).ConfigureAwait(false);

        // Something else still works with the stored data, so that whoever leaves can't be finished yet.
        var gate = new TaskCompletionSource();
        var busy = this._player.RunPersistenceExclusiveAsync(() => new ValueTask(gate.Task)).AsTask();
        Task? ending = null;
        this._views.OnMoney = () => ending ??= how switch
        {
            "dies" => this.KillAsync(),
            "warps" => this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 100, 100, 100, 100)).AsTask(),
            _ => this._player.RemoveFromGameAsync().AsTask(),
        };
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        var status = this._player.MuHelper.Status;
        gate.SetResult();
        await busy.ConfigureAwait(false);
        await ending!.ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(MuHelperStatus.Disabled));
        if (how != "dies")
        {
            this.AssertViews(how == "warps" ? ["helper on 2000"] : ["helper on 2000", "helper off"]);
        }
        else
        {
            // The client is only told while the player isn't known as dead yet.
            this._world.Clock.Advance(5000);
            Assert.That(() => this._player.IsAlive, Is.True.After(2000, 5));
        }
    }

    /// <summary>As before, the settings of the login stay, and nobody can stop a helper after the feature was switched off.</summary>
    [Test]
    public async Task OldSettingsAsync()
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()!.Configuration = new() { Enabled = false };
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Disabled).ConfigureAwait(false);
        this.AdvanceInterval();
        this.AssertViews("helper on 2000", "The helper is switched off on this server.", "helper costs 2000");
        await this._player.MuHelper.DisposeAsync().ConfigureAwait(false);
        this.AssertViews("helper off");
    }

    /// <summary>A payment which has just begun when the helper stops takes nothing any more.</summary>
    [Test]
    public async Task StopsJustBeforeThePaymentAsync()
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        await this._action.ChangeHelperStateAsync(this._player, MuHelperStatus.Enabled).ConfigureAwait(false);
        this._world.Clock.OnTimestamp = () => _ = this._player.MuHelper.StopAsync();
        this.AdvanceInterval();
        this.AssertViews("helper on 2000", "helper off");
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((this._world.Clock.OnTimestamp, this._player.Money), Is.EqualTo(((Action?)null, 98000)));
    }

    /// <summary>A second start while the first one pays doesn't pay again.</summary>
    [Test]
    public async Task StartsTwiceAsync()
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        Task<bool>? second = null;
        this._views.OnMoney = () =>
        {
            this._views.OnMoney = null;
            second = Task.Run(() => this._player.MuHelper.TryStartAsync().AsTask());
            second.Wait(100);
        };
        Assert.That(await this._player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        Assert.That((await second!.ConfigureAwait(false), this._player.Money), Is.EqualTo((false, 98000)));
    }

    /// <summary>Many starts at once cost once, and a stop after them is the last word.</summary>
    [Test]
    public async Task ManyAtOnceAsync()
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        var started = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => this._player.MuHelper.TryStartAsync().AsTask()))).ConfigureAwait(false);
        Assert.That((started.Count(x => x), this._player.Money), Is.EqualTo((1, 98000)));
        await this._player.MuHelper.StopAsync().ConfigureAwait(false);
        Assert.That(this._player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
    }

    /// <summary>The settings are kept as they are, also if they make no sense, and sent back. The caller can use its memory again.</summary>
    /// <param name="realm">The realm.</param>
    [Test]
    public async Task SaveSettingsAsync([Values] RealmKind realm)
    {
        this._world.Realm = realm;
        await this.EnterAsync(1).ConfigureAwait(false);
        byte[] data = [1, 2, 255];
        await new UpdateMuHelperConfigurationAction().SaveDataAsync(this._player, data).ConfigureAwait(false);
        data[0] = 9;
        this.AssertViews("helper has 0102FF");
        Assert.That(this._views.MuHelperSettings.ToArray(), Is.EqualTo(new byte[] { 1, 2, 255 }));
        Assert.That(this._player.SelectedCharacter!.MuHelperConfiguration, Is.EqualTo(new byte[] { 1, 2, 255 }));
        await new UpdateMuHelperConfigurationAction().SaveDataAsync(this._player, default).ConfigureAwait(false);
        this.AssertViews("helper has");
        Assert.That(this._player.SelectedCharacter!.MuHelperConfiguration, Is.Empty);
    }

    /// <summary>Without a character nothing is kept.</summary>
    [Test]
    public async Task SaveSettingsWithoutCharacterAsync()
    {
        (this._player, this._views) = await this._world.LogInAsync().ConfigureAwait(false);
        await new UpdateMuHelperConfigurationAction().SaveDataAsync(this._player, new byte[] { 1 }).ConfigureAwait(false);
        this.AssertViews();
    }

    private async Task EnterAsync(int level, bool isVip = false, int masterLevel = 0, int money = 100000, byte x = 100)
    {
        var character = this._world.Character(x);
        character.Inventory!.Money = money;
        foreach (var (attribute, value) in new[] { (Stats.Level, level), (Stats.MasterLevel, masterLevel), (Stats.IsVip, isVip ? 1 : 0) })
        {
            character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
        }

        (this._player, this._views) = await this._world.EnterAsync(character).ConfigureAwait(false);
    }

    private async Task KillAsync()
    {
        await this._player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(this._player.IsAlive, Is.False);
    }

    private void AdvanceInterval()
    {
        // Both the payment timer and the 1-minute daily-time flush timer run while active.
        Assert.That(() => this._world.Clock.RunningDelays, Is.EqualTo(2).After(2000, 5));
        this._world.Clock.Advance(300_000);
    }

    /// <summary>Compares what is shown about the helper since the last time.</summary>
    private void AssertViews(params string[] expected)
    {
        List<string> log = [];
        Assert.That(
            () =>
            {
                log.AddRange(this._views.TakeLog().Where(x => x.StartsWith("helper", StringComparison.Ordinal) || x.StartsWith("BlueNormal", StringComparison.Ordinal)));
                return log.Select(x => x.Replace("BlueNormal: ", string.Empty, StringComparison.Ordinal).Trim());
            },
            Is.EqualTo(expected).After(2000, 5));
    }
}
