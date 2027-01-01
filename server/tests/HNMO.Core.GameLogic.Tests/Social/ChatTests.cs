// <copyright file="ChatTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Social;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Tests for chatting. A is in a party with B and D, and sees B and C. D and E are far away.</summary>
[TestFixture]
internal class ChatTests
{
    private readonly Dictionary<string, (Player Player, PlayerViews Views)> _all = [];
    private readonly ChatMessageAction _action = new();
    private readonly PlugIn _plugIn = new();
    private PlayerWorld _world = null!;

    private Player Sender => this._all["A"].Player;

    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new();
        this._all.Clear();
        this._plugIn.Log.Clear();
        this._plugIn.Cancel = false;
        foreach (var (name, x) in new[] { ("A", 100), ("B", 101), ("C", 102), ("D", 200), ("E", 201) })
        {
            var character = this._world.Character((byte)x);
            character.Name = name;
            var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
            this._all.Add(name, (player, views));
            this._world.Players.Add(player);
        }

        var party = this._world.PartyManager.CreateParty(this.Sender, this._all["B"].Player)!;
        Assert.That(party.Add(this._all["D"].Player), Is.True);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IChatMessageReceivedPlugIn>(this._plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IWhisperMessageReceivedPlugIn>(this._plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IChatMessageSentPlugIn>(this._plugIn);
        this._world.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, HelloCommand>();
        this._world.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, MasterCommand>();
        this.TakeLogs();
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all.Values)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>A message without a sign goes to those who see the player.</summary>
    [Test]
    public async Task NormalAsync()
    {
        await this.WriteAsync("hi ~").ConfigureAwait(false);
        this.AssertLogs(("A", ["Normal A: hi ~"]), ("B", ["Normal A: hi ~"]), ("C", ["Normal A: hi ~"]));
        Assert.That(this._plugIn.Log, Is.EqualTo(new[] { "received A Normal hi ~", "sent A Normal hi ~ to nobody" }));
        await this.WriteAsync(string.Empty).ConfigureAwait(false);
        this.AssertLogs();
    }

    /// <summary>The party sees it everywhere, and nobody else. Without a party nobody does.</summary>
    [Test]
    public async Task PartyAsync()
    {
        await this.WriteAsync("~hi").ConfigureAwait(false);
        this.AssertLogs(("A", ["Party A: ~hi"]), ("B", ["Party A: ~hi"]), ("D", ["Party A: ~hi"]));
        Assert.That(this._plugIn.Log, Is.EqualTo(new[] { "received A Party ~hi", "sent A Party ~hi to nobody" }));
        await this._action.ChatMessageAsync(this._all["C"].Player, string.Empty, "~hi", false).ConfigureAwait(false);
        this.AssertLogs();
        Assert.That(this._plugIn.Log, Has.Count.EqualTo(2));
    }

    /// <summary>The servers give messages of a guild or an alliance to the members.</summary>
    [Test]
    public async Task GuildAsync()
    {
        await this.WriteAsync("@hi").ConfigureAwait(false);
        await this.WriteAsync("@@hi").ConfigureAwait(false);
        Assert.That((this._world.Servers.TakeLog(), this._plugIn.Log), Is.EqualTo((Array.Empty<string>(), new List<string>())));
        this.Sender.GuildStatus = new(7, GuildPosition.NormalMember);
        await this.WriteAsync("@hi").ConfigureAwait(false);
        await this.WriteAsync("@@hi").ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog(), Is.EqualTo(new[] { "GuildMessageAsync 7 A @hi", "AllianceMessageAsync 7 A @@hi" }));
        Assert.That(this._plugIn.Log, Is.EqualTo(new[] { "received A Guild @hi", "sent A Guild @hi to nobody", "received A Alliance @@hi", "sent A Alliance @@hi to nobody" }));
        this.AssertLogs();
    }

    /// <summary>Only a game master shows golden messages to the whole server. The families are a part of their own.</summary>
    [Test]
    public async Task GlobalAsync()
    {
        await this.WriteAsync("!hi").ConfigureAwait(false);
        await this.WriteAsync("$hi").ConfigureAwait(false);
        this.AssertLogs();
        Assert.That(this._plugIn.Log, Is.Empty);
        this.Sender.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await this.WriteAsync("!hi !").ConfigureAwait(false);
        string[] expected = ["GoldenCenter: hi !"];
        this.AssertLogs(("A", expected), ("B", expected), ("C", expected), ("D", expected), ("E", expected));
        Assert.That(this._plugIn.Log, Is.EqualTo(new[] { "received A GlobalNotification hi !", "sent A GlobalNotification hi ! to nobody" }));
    }

    /// <summary>One player gets a whispered message, whatever its first character is.</summary>
    [Test]
    public async Task WhisperAsync()
    {
        await this.WhisperAsync("e", "/hi").ConfigureAwait(false);
        this.AssertLogs(("E", ["Whisper A: /hi"]));
        Assert.That(this._plugIn.Log, Is.EqualTo(new[] { "whisper A /hi to E", "sent A Whisper /hi to E" }));
        await this.WhisperAsync("F", "hi").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: This player is not in the game."]));
        var rules = new TestChatRules();
        this._world.ChatRules = rules;
        await this.WhisperAsync("F", "hi").ConfigureAwait(false);
        this.AssertLogs();
        Assert.That(rules.Log, Is.EqualTo(new[] { "allowed A hi", "whisper A F hi" }));
        Assert.That(this._plugIn.Log, Has.Count.EqualTo(2));
    }

    /// <summary>A plug-in can prevent every kind of message.</summary>
    [Test]
    public async Task CancelAsync()
    {
        this._plugIn.Cancel = true;
        this.Sender.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        this.Sender.GuildStatus = new(7, GuildPosition.NormalMember);
        foreach (var message in new[] { "1", "~2", "@3", "@@4", "!5" })
        {
            await this.WriteAsync(message).ConfigureAwait(false);
        }

        await this.WhisperAsync("E", "6").ConfigureAwait(false);
        this.AssertLogs();
        Assert.That(this._world.Servers.TakeLog(), Is.Empty);
        Assert.That(this._plugIn.Log, Is.EqualTo(new[] { "received A Normal 1", "received A Party ~2", "received A Guild @3", "received A Alliance @@4", "received A GlobalNotification 5", "whisper A 6 to E" }));
    }

    /// <summary>Whoever is banned from chatting is told for how long, but can still use commands.</summary>
    [Test]
    public async Task BanAsync()
    {
        var account = this.Sender.Account!;
        foreach (var (seconds, expected) in new[] { (61, "BlueNormal: You can chat again in 2 minutes."), (60, "BlueNormal: You can chat again in 60 seconds."), (0.5, "BlueNormal: You can chat again in 1 seconds.") })
        {
            account.ChatBanUntil = this._world.Clock.UtcNow.AddSeconds(seconds);
            await this.WriteAsync("hi").ConfigureAwait(false);
            await this.WhisperAsync("E", "hi").ConfigureAwait(false);
            this.AssertLogs(("A", [expected, expected]));
        }

        await this.WriteAsync("/hello").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: /hello"]));
        account.ChatBanUntil = this._world.Clock.UtcNow;
        await this.WhisperAsync("E", "hi").ConfigureAwait(false);
        this.AssertLogs(("E", ["Whisper A: hi"]));
    }

    /// <summary>A muted account or character can't chat until the end, and gets the notice.</summary>
    /// <param name="kind">What is muted.</param>
    /// <returns>The task.</returns>
    [TestCase(BlockKind.AccountMute)]
    [TestCase(BlockKind.CharacterMute)]
    public async Task MuteAsync(BlockKind kind)
    {
        var now = this._world.Clock.UtcNow;
        var block = new AccountBlock("Quiet", "Im lặng", "Host", now.AddSeconds(5)) { Kind = kind };
        await this._world.AccountBlocks.AddAsync(kind == BlockKind.AccountMute ? this.Sender.Account!.LoginName : "a", block, now).ConfigureAwait(false);
        await this.WriteAsync("hi").ConfigureAwait(false);
        await this.WhisperAsync("E", "hi").ConfigureAwait(false);
        var expectedNotice = this._world.AccountBlocks.CreateNotice(block);
        var notice = "notice " + expectedNotice.Json;
        this.AssertLogs(("A", [notice, "BlueNormal: " + expectedNotice.Text, notice, "BlueNormal: " + expectedNotice.Text]));
        await this.WriteAsync("/hello").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: /hello"]));
        this._world.Clock.Advance(5_000);
        await this.WhisperAsync("E", "hi").ConfigureAwait(false);
        this.AssertLogs(("E", ["Whisper A: hi"]));
    }

    /// <summary>Without the list of the blocks nobody can chat. It's logged at most once a minute.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoBlockListAsync()
    {
        this._world.AccountBlocks = null!;
        await this.WriteAsync("hi").ConfigureAwait(false);
        await this.WhisperAsync("E", "hi").ConfigureAwait(false);
        this._world.Clock.Advance(59_999);
        await this.WriteAsync("hi").ConfigureAwait(false);
        this.AssertLogs();
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(1));
        this._world.Clock.Advance(1);
        await this.WriteAsync("hi").ConfigureAwait(false);
        this.AssertLogs();
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(2));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>The rules of HNMO can prevent a message. A ban comes first.</summary>
    [Test]
    public async Task RulesAsync()
    {
        var rules = new TestChatRules { Answer = false };
        this._world.ChatRules = rules;
        await this.WriteAsync("hi").ConfigureAwait(false);
        this.AssertLogs();
        this.Sender.Account!.ChatBanUntil = this._world.Clock.UtcNow.AddDays(1);
        await this.WriteAsync("hi").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: You can chat again in 1440 minutes."]));
        Assert.That((rules.Log, this._plugIn.Log), Is.EqualTo((new List<string> { "allowed A hi" }, new List<string>())));
    }

    /// <summary>The first word names the command, in exact letters. An unknown one does nothing.</summary>
    [Test]
    public async Task CommandAsync()
    {
        await this.WriteAsync("/hello you two").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: /hello you two"]));
        foreach (var unknown in new[] { "/Hello", "/hell", "/helloyou", "/" })
        {
            await this.WriteAsync(unknown).ConfigureAwait(false);
        }

        this.AssertLogs();
        Assert.That(this._plugIn.Log, Is.Empty);
    }

    /// <summary>Commands for game masters are refused and noted for others. A game master needs the permission.</summary>
    [Test]
    public async Task GameMasterCommandAsync()
    {
        var rules = new TestChatRules();
        this._world.ChatRules = rules;
        await this.WriteAsync("/master 1").ConfigureAwait(false);
        this.AssertLogs();
        Assert.That(this._world.Logger.Errors.Count, Is.EqualTo(1));
        this._world.Logger.Errors.Clear();
        this.Sender.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await this.WriteAsync("/master 2").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: /master 2"]));
        rules.Answer = false;
        await this.WriteAsync("/master 3").ConfigureAwait(false);
        this.AssertLogs();
        await this.WriteAsync("/hello").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: /hello"]));
        Assert.That(rules.Log, Is.EqualTo(new[] { "refused A /master /master 1", "use A /master /master 2", "use A /master /master 3" }));
    }

    /// <summary>Only the refusal of a command for game masters is noted, but not that of one which asks for less.</summary>
    [Test]
    public async Task RefusedCommandAsync()
    {
        var rules = new TestChatRules();
        this._world.ChatRules = rules;
        this._world.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, HelperCommand>();
        await this.WriteAsync("/helper").ConfigureAwait(false);
        this.AssertLogs();
        Assert.That((this._world.Logger.Errors.Count, rules.Log.Count), Is.EqualTo((1, 0)));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>In the Arena, and during a trade, only the commands of game masters work.</summary>
    [Test]
    public async Task NoCommandAsync()
    {
        this.Sender.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        this._world.Realm = RealmKind.Arena;
        await this.WriteAsync("/hello").ConfigureAwait(false);
        await this.WriteAsync("/master").ConfigureAwait(false);
        await this.WriteAsync("hi").ConfigureAwait(false);
        this.AssertLogs(
            ("A", ["BlueNormal: You can't use chat commands in the Arena: everyone plays the same arena characters.", "BlueNormal: /master", "Normal A: hi"]),
            ("B", ["Normal A: hi"]),
            ("C", ["Normal A: hi"]));
        this._world.Realm = RealmKind.Classic;
        this.Sender.BackupInventory = new(this.Sender.Inventory!);
        await this.WriteAsync("/hello").ConfigureAwait(false);
        await this.WriteAsync("/master").ConfigureAwait(false);
        this.AssertLogs(("A", ["BlueNormal: Close the trade or crafting window before using a command.", "BlueNormal: /master"]));
        this.Sender.BackupInventory = null;
    }

    /// <summary>Whoever has left the world can't chat.</summary>
    [Test]
    public async Task WithoutCharacterAsync()
    {
        var (player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        await this._action.ChatMessageAsync(player, "E", "hi", true).ConfigureAwait(false);
        this.AssertLogs();
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Longer signs are looked for first.</summary>
    [Test]
    public void Order()
        => Assert.That(new[] { string.Empty, "@", "/", "@@" }.Order(this._action), Is.EqualTo(new[] { "@@", "/", "@", string.Empty }));

    private ValueTask WriteAsync(string message) => this._action.ChatMessageAsync(this.Sender, "E", message, false);

    private ValueTask WhisperAsync(string name, string message) => this._action.ChatMessageAsync(this.Sender, name, message, true);

    private void TakeLogs()
    {
        foreach (var (_, views) in this._all.Values)
        {
            views.TakeLog();
        }
    }

    private void AssertLogs(params (string Name, string[] Log)[] expected)
        => Assert.That(this._all.Select(x => (x.Key, x.Value.Views.TakeLog())).Where(x => x.Item2.Length > 0), Is.EqualTo(expected));

    [PlugIn]
    [Guid("5D7E41E5-6E0B-4B8E-9D58-3A0C7C6B0D11")]
    private sealed class PlugIn : IChatMessageReceivedPlugIn, IWhisperMessageReceivedPlugIn, IChatMessageSentPlugIn
    {
        public List<string> Log { get; } = [];

        public bool Cancel { get; set; }

        public ValueTask ChatMessageReceivedAsync(ChatMessageReceivedArgs args)
        {
            this.Log.Add($"received {args.Sender.Name} {args.MessageType} {args.Message}");
            args.Cancel = this.Cancel;
            return default;
        }

        public ValueTask WhisperMessageReceivedAsync(WhisperMessageReceivedArgs args)
        {
            this.Log.Add($"whisper {args.Sender.Name} {args.Message} to {args.Receiver.Name}");
            args.Cancel = this.Cancel;
            return default;
        }

        public ValueTask ChatMessageSentAsync(Player sender, string message, ChatMessageType messageType, Player? receiver)
        {
            this.Log.Add($"sent {sender.Name} {messageType} {message} to {receiver?.Name ?? "nobody"}");
            return default;
        }
    }

    [PlugIn]
    [Guid("5D7E41E5-6E0B-4B8E-9D58-3A0C7C6B0D12")]
    private sealed class HelloCommand : IChatCommandPlugIn
    {
        public string Key => "/hello";

        public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

        public ValueTask HandleCommandAsync(Player player, string command)
            => player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(command, MessageType.BlueNormal));
    }

    [PlugIn]
    [Guid("5D7E41E5-6E0B-4B8E-9D58-3A0C7C6B0D14")]
    private sealed class HelperCommand : IChatCommandPlugIn
    {
        public string Key => "/helper";

        public CharacterStatus MinCharacterStatusRequirement => (CharacterStatus)2;

        public ValueTask HandleCommandAsync(Player player, string command) => throw new InvalidOperationException("Nobody may use it.");
    }

    [PlugIn]
    [Guid("5D7E41E5-6E0B-4B8E-9D58-3A0C7C6B0D13")]
    private sealed class MasterCommand : IChatCommandPlugIn
    {
        public string Key => "/master";

        public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

        public ValueTask HandleCommandAsync(Player player, string command)
            => player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(command, MessageType.BlueNormal));
    }
}
