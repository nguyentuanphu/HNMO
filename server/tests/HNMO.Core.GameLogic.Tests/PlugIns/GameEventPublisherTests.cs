// <copyright file="GameEventPublisherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameEvents;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.CastleSiege;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what other programs are told about players, monsters, invasions and the castle siege.</summary>
[TestFixture]
internal sealed class GameEventPublisherTests : CastleSiegeTestBase
{
    private readonly GameEventPublisherPlugIn _publisher = new();
    private readonly List<GameEvent> _events = [];

    /// <summary>Notes the events of server 3.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpEventsAsync()
    {
        this._events.Clear();
        this._publisher.Configuration = null;
        await this.ReplaceGameAsync(3).ConfigureAwait(false);
        this.World.Servers.Answers["GameEventAsync"] = x =>
        {
            this._events.Add((GameEvent)x[0]!);
            return null;
        };
    }

    /// <summary>The settings which a new installation gets.</summary>
    [Test]
    public void DefaultSettings()
    {
        var settings = (GameEventPublisherConfiguration)this._publisher.CreateDefaultConfig();
        Assert.That(
            new[]
            {
                settings.PublishMiniGameEvents, settings.PublishInvasionEvents, settings.PublishCastleSiegeEvents, settings.PublishGlobalNotices, settings.PublishExcellentItemDrops,
                settings.PublishAncientItemDrops, settings.PublishBossKills, settings.PublishLevelMilestones,
            },
            Is.All.True);
        Assert.That((settings.PublishChatMessages, settings.BossMonsterNumbers.Count, settings.MasterLevelMilestones.Count), Is.EqualTo((false, 0, 0)));
        Assert.That(settings.LevelMilestones, Is.EqualTo(new[] { 400 }));
    }

    /// <summary>The beginning and the end of an invasion.</summary>
    /// <param name="isEnabled">Whether they are told.</param>
    /// <param name="maps">The announced maps.</param>
    /// <param name="expected">Their names.</param>
    /// <returns>The task.</returns>
    [TestCase(true, "Lorencia", "Lorencia")]
    [TestCase(true, "Lorencia,,Noria", "Lorencia, Noria")]
    [TestCase(true, "X", "X")]
    [TestCase(true, "", null)]
    [TestCase(false, "Lorencia", null)]
    public async Task InvasionAsync(bool isEnabled, string maps, string? expected)
    {
        this._publisher.Configuration = new() { PublishInvasionEvents = isEnabled };
        await this._publisher.InvasionStartedAsync(this.Game, new GoldenInvasionPlugIn(), [.. maps.Split(',').Select(x => new Model.GameMapDefinition { Name = x })]).ConfigureAwait(false);
        await this._publisher.InvasionEndedAsync(this.Game, new GoldenInvasionPlugIn()).ConfigureAwait(false);
        var now = this.World.Clock.UtcNow;
        this.Expect(isEnabled ? [new InvasionStartedEvent(3, now, "Golden Invasion", expected), new InvasionEndedEvent(3, now, "Golden Invasion")] : []);
    }

    /// <summary>A game which doesn't know other servers tells nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AloneAsync()
    {
        var alone = this.Create();
        await using var end = alone.ConfigureAwait(false);
        await this._publisher.InvasionStartedAsync(alone, new GoldenInvasionPlugIn(), []).ConfigureAwait(false);
        this.Expect();
    }

    /// <summary>Each state of the siege, with the owner of the castle.</summary>
    /// <param name="isEnabled">Whether it's told.</param>
    /// <param name="hasOwner">Whether the castle has an owner.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleSiegeAsync([Values] bool isEnabled, [Values] bool hasOwner)
    {
        this._publisher.Configuration = new() { PublishCastleSiegeEvents = isEnabled };
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        var owner = await this.AddGuildAsync("Owners").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (hasOwner, owner.Id)).ConfigureAwait(false);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICastleSiegeStateChangedPlugIn>(this._publisher);
        await this.GoToAsync(DayOfWeek.Monday, "12:00").ConfigureAwait(false);
        Assert.That(this.Siege.State, Is.EqualTo(CastleSiegeState.RegisterGuild));
        this._events.Clear();
        await this.GoToAsync(DayOfWeek.Tuesday, "01:00").ConfigureAwait(false);
        Assert.That((this.Siege.State, this.Siege.IsDeciding), Is.EqualTo((CastleSiegeState.Idle2, true)));
        this.Expect(isEnabled ? [new CastleSiegeStateChangedEvent(0, this.World.Clock.UtcNow, "Idle2", hasOwner ? "Owners" : null)] : []);
    }

    /// <summary>Rare items are told, others aren't, and none if another part posts them.</summary>
    /// <param name="kind">The kind of item.</param>
    /// <param name="setting">Which kind isn't told.</param>
    /// <param name="isExpected">Whether it's told.</param>
    /// <returns>The task.</returns>
    [TestCase("usual", "", false)]
    [TestCase("lucky", "", false)]
    [TestCase("excellent", "", true)]
    [TestCase("excellent", "ancient", true)]
    [TestCase("excellent", "excellent", false)]
    [TestCase("ancient", "", true)]
    [TestCase("ancient", "excellent", true)]
    [TestCase("ancient", "ancient", false)]
    [TestCase("excellent", "posted", false)]
    public async Task RareItemAsync(string kind, string setting, bool isExpected)
    {
        this._publisher.Configuration = new() { PublishExcellentItemDrops = setting != "excellent", PublishAncientItemDrops = setting != "ancient" };
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = new World.ServerGame(this.World, 3, RealmKind.SeasonSix) { DiscordSettings = new Posts(setting == "posted") };
        var (player, _) = await this.ComeAsync("Bob").ConfigureAwait(false);
        await using var end = player.ConfigureAwait(false);
        var definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Name = "Sword||vi=Kiếm" };
        var item = ModelBuilder.Item(definition);
        if (kind is "lucky" or "excellent")
        {
            item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(kind == "lucky" ? ItemOptionTypes.Luck : ItemOptionTypes.Excellent), Level = 1 });
        }
        else if (kind == "ancient")
        {
            item.ItemSetGroups.Add(ModelBuilder.Set([definition], ModelBuilder.Option(ItemOptionTypes.AncientOption)).Items.Single());
        }

        using var monster = this.Monster(5);
        await this._publisher.MonsterItemDroppedAsync(monster, player, new DroppedItem(item, new(1, 1), monster.CurrentMap, TimeSpan.FromSeconds(1), null, this.World.Clock)).ConfigureAwait(false);
        this.Expect(isExpected ? [new MonsterItemDroppedEvent(3, this.World.Clock.UtcNow, "Sword", "Dragon", "Lorencia", "Bob")] : []);
    }

    /// <summary>The death of a monster which is a boss by the settings.</summary>
    /// <param name="number">Its number. The bosses are 5 and 7.</param>
    /// <param name="killer">Who kills it.</param>
    /// <param name="isEnabled">Whether it's told.</param>
    /// <param name="isExpected">Whether there is an event.</param>
    /// <returns>The task.</returns>
    [TestCase(5, "player", true, true)]
    [TestCase(7, "player", true, true)]
    [TestCase(6, "player", true, false)]
    [TestCase(5, "player", false, false)]
    [TestCase(5, "monster", true, false)]
    public async Task BossAsync(int number, string killer, bool isEnabled, bool isExpected)
    {
        this._publisher.Configuration = new() { PublishBossKills = isEnabled, BossMonsterNumbers = [5, 7] };
        var (player, _) = await this.ComeAsync("Bob").ConfigureAwait(false);
        await using var end = player.ConfigureAwait(false);
        using var monster = this.Monster((short)number);
        await this._publisher.AttackableGotKilledAsync(monster, killer == "player" ? player : monster).ConfigureAwait(false);
        await this._publisher.AttackableGotKilledAsync(player, player).ConfigureAwait(false);
        this.Expect(isExpected ? [new BossKilledEvent(3, this.World.Clock.UtcNow, "Bob", "Dragon", "Lorencia")] : []);
    }

    /// <summary>A level of the settings, with the class of the character.</summary>
    /// <param name="isMaster">Whether it's a master level.</param>
    /// <param name="level">The level. The ones of the settings are 380 and 400, and the master level 50.</param>
    /// <param name="setting">What is special.</param>
    /// <param name="isExpected">Whether it's told.</param>
    /// <returns>The task.</returns>
    [TestCase(false, 400, "", true)]
    [TestCase(false, 380, "", true)]
    [TestCase(false, 399, "", false)]
    [TestCase(false, 50, "", false)]
    [TestCase(false, 400, "disabled", false)]
    [TestCase(false, 400, "bot", false)]
    [TestCase(true, 50, "", true)]
    [TestCase(true, 51, "", false)]
    public async Task LevelAsync(bool isMaster, int level, string setting, bool isExpected)
    {
        this._publisher.Configuration = new() { PublishLevelMilestones = setting != "disabled", LevelMilestones = [380, 400], MasterLevelMilestones = [50] };
        this.World.Class.Name = "Knight||vi=Hiệp sĩ";
        var (player, _) = await this.ComeAsync("Bob", level: isMaster ? 400 : level).ConfigureAwait(false);
        await using var end = player.ConfigureAwait(false);
        player.Account!.IsBot = setting == "bot";
        if (isMaster)
        {
            player.Attributes!.AddElement(new SimpleElement(level - player.Attributes[Stats.MasterLevel]), Stats.MasterLevel);
            await this._publisher.CharacterMasterLeveledUpAsync(player).ConfigureAwait(false);
        }
        else
        {
            await this._publisher.CharacterLeveledUpAsync(player).ConfigureAwait(false);
        }

        this.Expect(isExpected ? [new CharacterLevelMilestoneEvent(3, this.World.Clock.UtcNow, "Bob", "Knight", level, isMaster)] : []);
    }

    /// <summary>Who has left has no level any more, and that isn't a milestone.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LevelWithoutValuesAsync()
    {
        this._publisher.Configuration = new() { LevelMilestones = [1], MasterLevelMilestones = [1] };
        var (player, _) = await this.ComeAsync("Bob", level: 1).ConfigureAwait(false);
        await player.DisposeAsync().ConfigureAwait(false);
        Assert.That(player.Attributes, Is.Null);
        await this._publisher.CharacterLeveledUpAsync(player).ConfigureAwait(false);
        await this._publisher.CharacterMasterLeveledUpAsync(player).ConfigureAwait(false);
        this.Expect();
    }

    /// <summary>Messages for a guild, an alliance and the world are told if the host wants it; the others never are.</summary>
    /// <param name="type">The kind of message.</param>
    /// <param name="channel">The channel, if there is one.</param>
    /// <param name="target">The number of the guild; 0 for the world.</param>
    /// <returns>The task.</returns>
    [TestCase(ChatMessageType.Guild, GameChatChannel.Guild, "GUILD")]
    [TestCase(ChatMessageType.Alliance, GameChatChannel.Alliance, "GUILD")]
    [TestCase(ChatMessageType.World, GameChatChannel.World, "0")]
    [TestCase(ChatMessageType.Normal, null, null)]
    [TestCase(ChatMessageType.Party, null, null)]
    [TestCase(ChatMessageType.Whisper, null, null)]
    [TestCase(ChatMessageType.Gens, null, null)]
    [TestCase(ChatMessageType.Command, null, null)]
    public async Task ChatAsync(ChatMessageType type, GameChatChannel? channel, string? target)
    {
        await this.AddGuildAsync("Owners").ConfigureAwait(false);
        var (player, _) = await this.ComeAsync("Bob", 1).ConfigureAwait(false);
        await using var end = player.ConfigureAwait(false);
        await this._publisher.ChatMessageSentAsync(player, "Hello", type, null).ConfigureAwait(false);
        this.Expect();
        this._publisher.Configuration = new() { PublishChatMessages = true };
        await this._publisher.ChatMessageSentAsync(player, "@@Hello", type, null).ConfigureAwait(false);
        var guild = $"{player.GuildStatus?.GuildId}";
        Assert.That(guild, Is.Not.Empty.And.Not.EqualTo("0"));
        this.Expect(channel is { } value ? [new ChatMessageEvent(3, this.World.Clock.UtcNow, value, "Bob", value == GameChatChannel.World ? "@@Hello" : "Hello", target == "GUILD" ? guild : target)] : []);
    }

    /// <summary>A message of a game master to everybody.</summary>
    /// <param name="isEnabled">Whether it's told.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoticeAsync([Values] bool isEnabled)
    {
        this._publisher.Configuration = new() { PublishGlobalNotices = isEnabled, PublishChatMessages = true };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatMessageSentPlugIn>(this._publisher);
        var (player, _) = await this.ComeAsync("Bob").ConfigureAwait(false);
        await using var end = player.ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = DataModel.Entities.CharacterStatus.GameMaster;
        await new ChatMessageGlobalNotificationProcessor().ProcessMessageAsync(player, ("!Hello", string.Empty)).ConfigureAwait(false);
        this.Expect(isEnabled ? [new GlobalNoticeEvent(3, this.World.Clock.UtcNow, "Hello", MessageType.GoldenCenter)] : []);
    }

    private void Expect(params GameEvent[] events) => Assert.That(this._events, Is.EqualTo(events));

    private Monster Monster(short number)
    {
        var definition = (Model.MonsterDefinition)MonsterAttributeTests.CreateDefinition([(Stats.MaximumHealth, 100)]);
        (definition.Number, definition.Designation) = (number, "Dragon||vi=Rồng");
        ((Model.GameMapDefinition)this.World.FirstMap.Definition).Name = "Lorencia";
        return new(new Model.MonsterSpawnArea { X1 = 1, X2 = 1, Y1 = 1, Y2 = 1 }, definition, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock);
    }

    private sealed class Posts(bool postsDrops) : IDiscordSettings
    {
        public bool PostsDrops => postsDrops;

        public ValueTask<DiscordIntegrationInfo> GetInfoAsync(Player player) => new(new DiscordIntegrationInfo());
    }
}
