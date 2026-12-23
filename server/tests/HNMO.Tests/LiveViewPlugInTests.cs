// <copyright file="LiveViewPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.Interfaces;
using Moq;

/// <summary>
/// Tests of <see cref="LiveViewPlugIn"/>: what it counts, what it saves and whom it tells what.
/// </summary>
[TestFixture]
public sealed class LiveViewPlugInTests
{
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/live-view-test";

    private static readonly DateTimeOffset Start = new(2026, 12, 23, 1, 0, 0, TimeSpan.Zero);

    private readonly List<(string Character, LiveAlertEntry Alert)> _pushed = [];
    private LiveAlertSubscriptionStore _subscriptions = null!;
    private LiveDailyHistoryStore _history = null!;
    private LiveViewConfig _settings = null!;
    private LiveViewPlugIn _plugIn = null!;
    private Player _player = null!;
    private bool _isLicensed;

    /// <summary>Creates a player in the world and the plug-in with stores in memory.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._pushed.Clear();
        this._isLicensed = true;
        this._subscriptions = new LiveAlertSubscriptionStore();
        this._history = new LiveDailyHistoryStore();
        this._settings = new LiveViewConfig { PushVipTier = 0 };
        this._plugIn = new LiveViewPlugIn
        {
            Settings = () => this._settings,
            History = () => this._history,
            Subscriptions = () => this._subscriptions,
            IsLicensed = () => this._isLicensed,
            Push = (_, _, subscription, alert) => this._pushed.Add((subscription.CharacterName, alert)),
        };
        this._player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        this._player.Account!.LoginName = "alice";
        this._player.SelectedCharacter!.Name = "Hero";
        await this._player.GameContext.AddPlayerAsync(this._player).ConfigureAwait(false);
        this.Subscribe();
    }

    /// <summary>Experience and played time are saved once for the day, and not again with the next save.</summary>
    [Test]
    public async Task SavesTheDayWithoutCountingTwiceAsync()
    {
        await this.TickAsync(0).ConfigureAwait(false);
        await this._plugIn.PlayerGainedExperienceAsync(this._player, 500, null!, false).ConfigureAwait(false);
        await this.TickAsync(5).ConfigureAwait(false);
        await this.TickAsync(65).ConfigureAwait(false);
        await this.TickAsync(130).ConfigureAwait(false);

        var day = this._history.Get("alice", "Hero").Single(d => d.ExpGained > 0);
        Assert.That(day.ExpGained, Is.EqualTo(500));
        Assert.That(this._history.Get("alice", "Hero").Sum(d => d.ActiveSeconds), Is.GreaterThan(5));
    }

    /// <summary>Nothing is saved or sent while the live view is off or not licensed.</summary>
    /// <param name="isEnabled">Whether the host switched it on.</param>
    /// <param name="isLicensed">Whether the licence has it.</param>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task DoesNothingWhenOffAsync(bool isEnabled, bool isLicensed)
    {
        this._settings.Enabled = isEnabled;
        this._isLicensed = isLicensed;
        await this.TickAsync(0).ConfigureAwait(false);
        await this._plugIn.PlayerGainedExperienceAsync(this._player, 500, null!, false).ConfigureAwait(false);
        await this._plugIn.AttackableGotKilledAsync(this._player, null).ConfigureAwait(false);
        await this.TickAsync(65).ConfigureAwait(false);
        await this.TickAsync(130).ConfigureAwait(false);
        Assert.That(this._history.Get("alice", "Hero"), Is.Empty);
        Assert.That(this._pushed, Is.Empty);
    }

    /// <summary>A death is told once, also when the character dies again at once; the text is there in both languages.</summary>
    [Test]
    public async Task TellsADeathOnceAsync()
    {
        await this.TickAsync(0).ConfigureAwait(false);
        await this._plugIn.AttackableGotKilledAsync(this._player, null).ConfigureAwait(false);
        await this._plugIn.AttackableGotKilledAsync(this._player, null).ConfigureAwait(false);

        Assert.That(this._pushed, Has.Count.EqualTo(1));
        var alert = this._pushed[0].Alert;
        Assert.Multiple(() =>
        {
            Assert.That(alert.Type, Is.EqualTo(nameof(LiveAlertEventType.Died)));
            Assert.That(alert.BodyEn, Does.Contain("Hero").And.Contain("killed"));
            Assert.That(alert.BodyVi, Does.Contain("Hero").And.Contain("giết"));
            Assert.That(this._player.LiveSessionTracker.GetNews(this._player.LiveSessionTracker.SessionId, 0, 0).Alerts, Has.Count.EqualTo(1));
        });
    }

    /// <summary>Another player as killer is another alert.</summary>
    [Test]
    public async Task TellsWhoKilledTheCharacterAsync()
    {
        var killer = await PlayerTestHelper.CreatePlayerAsync(this._player.GameContext).ConfigureAwait(false);
        killer.SelectedCharacter!.Name = "Villain";
        await this._plugIn.AttackableGotKilledAsync(this._player, killer).ConfigureAwait(false);
        Assert.That(this._pushed.Single().Alert.Type, Is.EqualTo(nameof(LiveAlertEventType.PkKilled)));
        Assert.That(this._pushed.Single().Alert.BodyEn, Does.Contain("Villain"));
    }

    /// <summary>Only a browser which chose the event gets it, and only when the VIP level of the account is enough.</summary>
    [Test]
    public async Task RespectsTheChosenEventsAndTheVipLevelAsync()
    {
        this._subscriptions.Unsubscribe("alice", Endpoint);
        this.Subscribe(nameof(LiveAlertEventType.LevelUp));
        await this._plugIn.AttackableGotKilledAsync(this._player, null).ConfigureAwait(false);
        Assert.That(this._pushed, Is.Empty);

        this._settings.PushVipTier = 1;
        this._plugIn.CharacterLeveledUp(this._player);
        Assert.That(this._pushed, Is.Empty);
    }

    /// <summary>A full bag is told once and again only after there was room.</summary>
    [Test]
    public async Task TellsAFullBagOnceAsync()
    {
        await this.TickAsync(0).ConfigureAwait(false);
        Assert.That(this._pushed, Is.Empty);
        await this.FillBagAsync().ConfigureAwait(false);
        await this.TickAsync(5).ConfigureAwait(false);
        await this.TickAsync(10).ConfigureAwait(false);
        await this.TickAsync(900).ConfigureAwait(false);
        Assert.That(this._pushed.Select(p => p.Alert.Type), Is.EqualTo(new[] { nameof(LiveAlertEventType.BagFull) }));
    }

    /// <summary>A lost connection is told after half a minute; a player who left on their own isn't told anything.</summary>
    /// <param name="leftOnPurpose">Whether the player left on their own.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TellsOnlyALostConnectionAsync(bool leftOnPurpose)
    {
        await this.TickAsync(0).ConfigureAwait(false);
        this._player.LiveSessionTracker.LeftOnPurpose = leftOnPurpose;
        await this._player.GameContext.RemovePlayerAsync(this._player).ConfigureAwait(false);
        await this.TickAsync(10).ConfigureAwait(false);
        Assert.That(this._pushed, Is.Empty);
        await this.TickAsync(40).ConfigureAwait(false);
        await this.TickAsync(80).ConfigureAwait(false);
        Assert.That(this._pushed.Select(p => p.Alert.Type), leftOnPurpose ? Is.Empty : Is.EqualTo(new[] { nameof(LiveAlertEventType.Disconnected) }));
    }

    /// <summary>An offline session which ended itself says why.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">A part of the English text.</param>
    [TestCase(LiveStopReason.NoZen, "zen")]
    [TestCase(LiveStopReason.TimeUp, "time")]
    [TestCase(LiveStopReason.SoldOut, "sold")]
    [TestCase(LiveStopReason.Died, "died")]
    [TestCase(LiveStopReason.Unavailable, "switched off")]
    public async Task TellsWhyAnOfflineSessionEndedAsync(LiveStopReason reason, string expected)
    {
        await this.TickAsync(0).ConfigureAwait(false);
        this._player.LiveSessionTracker.StopReason = reason;
        await this._player.GameContext.RemovePlayerAsync(this._player).ConfigureAwait(false);
        await this.TickAsync(40).ConfigureAwait(false);
        Assert.That(this._pushed.Single().Alert.Type, Is.EqualTo(nameof(LiveAlertEventType.Stopped)));
        Assert.That(this._pushed.Single().Alert.BodyEn, Does.Contain(expected));
    }

    /// <summary>What was counted for one character isn't given to the next one of the same player.</summary>
    [Test]
    public async Task KeepsTheCharactersApartAsync()
    {
        await this.TickAsync(0).ConfigureAwait(false);
        await this._plugIn.PlayerGainedExperienceAsync(this._player, 500, null!, false).ConfigureAwait(false);
        this._player.SelectedCharacter!.Name = "Second";
        await this.TickAsync(5).ConfigureAwait(false);
        await this._plugIn.PlayerGainedExperienceAsync(this._player, 70, null!, false).ConfigureAwait(false);
        await this.TickAsync(70).ConfigureAwait(false);
        Assert.That(this._history.Get("alice", "Hero").Sum(d => d.ExpGained), Is.EqualTo(500));
        Assert.That(this._history.Get("alice", "Second").Sum(d => d.ExpGained), Is.EqualTo(70));
    }

    /// <summary>The end of the VIP is told once per end, and once for a browser which watches two characters.</summary>
    [Test]
    public void MarksTheEndOfVipOnce()
    {
        this.Subscribe(character: "Second");
        var until = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var both = this._subscriptions.ListForEvent(LiveAlertEventType.VipEnding);
        Assert.That(both, Has.Count.EqualTo(2));
        Assert.That(both.Count(s => this._subscriptions.TryMarkEndOfVip(s, until)), Is.EqualTo(1));
        Assert.That(both.Count(s => this._subscriptions.TryMarkEndOfVip(s, until.AddDays(30))), Is.EqualTo(1));

        // Choosing the events again must not bring the same alert again.
        this.Subscribe();
        Assert.That(this._subscriptions.ListForEvent(LiveAlertEventType.VipEnding).Any(s => this._subscriptions.TryMarkEndOfVip(s, until.AddDays(30))), Is.False);
    }

    /// <summary>The history adds up in each season's own file and is read again after a restart.</summary>
    /// <param name="realm">The season.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void HistoryAddsUpInEachSeason(string realm)
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-live-history-");
        try
        {
            var entry = new LiveDailyHistoryEntry(LiveCharacterSessionTracker.ToSydneyDateKey(DateTimeOffset.UtcNow), 10, 20, 5, 1, 0, 1, 60);
            var path = Path.Combine(folder.FullName, "hnmo-state.json");
            var store = new LiveDailyHistoryStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(path, realm, LiveDailyHistoryStore.SectionKey));
            store.AddMany([("alice", "Hero", entry), ("alice", "Hero", entry)]);
            var again = new LiveDailyHistoryStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(path, realm, LiveDailyHistoryStore.SectionKey));
            Assert.That(again.Get("alice", "Hero").Single(), Is.EqualTo(entry with { ExpGained = 20, ZenGained = 40, ZenSpent = 10, Kills = 2, RareDrops = 2, ActiveSeconds = 120 }));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>The message for the browser has the chosen language and never the login name.</summary>
    [Test]
    public void PushMessageHasTheChosenLanguage()
    {
        var alert = LiveAlertTexts.Create(LiveAlertEventType.BagFull, "Hero", Start);
        var subscription = this._subscriptions.ListForAccount("alice").Single();
        Assert.That(LiveAlertPushQueue.BuildPayload(subscription, alert), Does.Contain("The bag is almost full").And.Not.Contain("alice"));
        using var document = System.Text.Json.JsonDocument.Parse(LiveAlertPushQueue.BuildPayload(subscription with { Language = "vi" }, alert));
        Assert.That(document.RootElement.GetProperty("title").GetString(), Is.EqualTo(alert.TitleVi));
        Assert.That(document.RootElement.GetProperty("url").GetString(), Is.EqualTo("/home.html#live"));
    }

    private ValueTask TickAsync(int seconds) => this._plugIn.TickAsync(this._player.GameContext, Start.AddSeconds(seconds));

    private void Subscribe(string? onlyEvent = null, string character = "Hero")
    {
        var key = new byte[65];
        key[0] = 4;
        var subscription = new LiveAlertSubscription("alice", "s6", character, Endpoint, Encode(key), Encode(new byte[16]), "en", onlyEvent is null ? Enum.GetNames<LiveAlertEventType>() : [onlyEvent], DateTimeOffset.UtcNow);
        Assert.That(this._subscriptions.TrySubscribe(subscription, out var error), Is.True, error);
    }

    private async Task FillBagAsync()
    {
        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.GetInventorySize(0); slot++)
        {
            var item = new Mock<Item>();
            item.SetupAllProperties();
            item.Setup(i => i.ItemOptions).Returns([]);
            item.Setup(i => i.ItemSetGroups).Returns([]);
            item.Object.Definition = new ItemDefinition { Width = 1, Height = 1, Group = 14, Number = 200 };
            item.Object.ItemSlot = slot;
            Assert.That(await this._player.Inventory!.AddItemAsync(slot, item.Object).ConfigureAwait(false), Is.True);
        }
    }

    private static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
