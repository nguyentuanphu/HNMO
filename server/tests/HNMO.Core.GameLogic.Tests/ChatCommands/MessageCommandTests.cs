// <copyright file="MessageCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GameEvents;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Social;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the commands which tell something to all players or to another guild.</summary>
[TestFixture]
internal sealed class MessageCommandTests : ChatCommandTestBase
{
    private readonly PostChatCommandPlugIn _post = new();

    /// <summary>A message for all servers, if the player may chat.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WorldChatAsync()
    {
        this.Add<WorldChatChatCommandPlugIn>();
        this.World.Servers.TakeLog();
        Assert.That(await this.WriteAsync(this.Bob, "/world  Hello  all ").ConfigureAwait(false), Is.Empty);
        Assert.That(this.World.Servers.TakeLog(), Is.EqualTo(new[] { "WorldChatMessageAsync Bob Hello  all" }));
        Assert.That(await this.WriteAsync(this.Bob, "/world").ConfigureAwait(false), Is.EqualTo("BlueNormal: The number of values is wrong. Needed: 1, given: 0."));
        var publisher = new GameEventPublisherPlugIn { Configuration = new() { PublishChatMessages = true } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatMessageSentPlugIn>(publisher);
        await this.WriteAsync(this.Bob, "/world Hello").ConfigureAwait(false);
        Assert.That(this.World.Servers.TakeLog().Last(), Does.StartWith("GameEventAsync ChatMessageEvent").And.Contain("Channel = World, SenderName = Bob, Message = Hello"));
        this.Bob.Account!.ChatBanUntil = this.World.Clock.UtcNow.AddSeconds(10);
        Assert.That(await this.WriteAsync(this.Bob, "/world Hello").ConfigureAwait(false), Is.EqualTo("BlueNormal: You can chat again in 10 seconds."));
        Assert.That(this.World.Servers.TakeLog(), Is.Empty);
    }

    /// <summary>A message for a price, with a time to wait.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PostAsync()
    {
        this._post.Configuration = new() { RequiredZen = 200 };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(this._post);
        this.Bob.TryAddMoney(500);
        Log(this.Bob);
        const string shown = "BlueNormal: [POST] Bob: Hello all";
        Assert.That(await this.WriteAsync(this.Bob, "/post Hello all").ConfigureAwait(false), Is.EqualTo($"money 300|{shown}"));
        Assert.That(Log(this.Admin), Is.EqualTo(shown));
        this.World.Clock.Advance(4999);
        Assert.That(await this.WriteAsync(this.Bob, "/post Hello all").ConfigureAwait(false), Is.EqualTo("BlueNormal: Wait 1 more seconds to /post."));
        this.World.Clock.Advance(1);
        Assert.That(await this.WriteAsync(this.Bob, "/post Hello all").ConfigureAwait(false), Is.EqualTo($"money 100|{shown}"));
        this.World.Clock.Advance(5000);
        Assert.That(await this.WriteAsync(this.Bob, "/post Hello all").ConfigureAwait(false), Is.EqualTo("BlueNormal: /post costs 200 zen."));
        this.Bob.TryAddMoney(300);
        Log(this.Bob);
        Log(this.Admin);
        this.Bob.Account!.ChatBanUntil = this.World.Clock.UtcNow.AddSeconds(10);
        Assert.That(await this.WriteAsync(this.Bob, "/post Hello all").ConfigureAwait(false), Is.EqualTo("BlueNormal: You can chat again in 10 seconds."));
        Assert.That((this.Bob.Money, Log(this.Admin)), Is.EqualTo((400, string.Empty)));
    }

    /// <summary>Without a price and a pause everybody can post at any time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreePostAsync()
    {
        this._post.Configuration = new() { RequiredZen = 0, CooldownSeconds = 0 };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(this._post);
        foreach (var text in new[] { "One", "Two" })
        {
            Assert.That(await this.WriteAsync(this.Bob, $"/post {text}").ConfigureAwait(false), Is.EqualTo($"BlueNormal: [POST] Bob: {text}"));
        }

        Assert.That(await this.WriteAsync(this.Bob, "/post").ConfigureAwait(false), Is.Empty);
    }

    /// <summary>What isn't allowed in the chat isn't posted, and costs nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedPostAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(this._post);
        this.World.ChatRules = new TestChatRules { Answer = false };
        this.Bob.TryAddMoney(500);
        Log(this.Bob);
        await this.WriteAsync(this.Bob, "/post Hello all").ConfigureAwait(false);
        Assert.That((this.Bob.Money, Log(this.Admin)), Is.EqualTo((500, string.Empty)));
    }

    /// <summary>The usual settings.</summary>
    [Test]
    public void DefaultSettings()
    {
        var settings = (PostChatCommandConfiguration)this._post.CreateDefaultConfig();
        Assert.That((settings.RequiredZen, settings.CooldownSeconds, settings.Prefix), Is.EqualTo((1_000, 5, "[POST]")));
    }

    /// <summary>A guild is challenged like in its window.</summary>
    /// <param name="command">The command.</param>
    /// <param name="type">The type of the match.</param>
    /// <returns>The task.</returns>
    [TestCase("/war", "Normal")]
    [TestCase("/battlesoccer", "Soccer")]
    public async Task ChallengeAsync(string command, string type)
    {
        this.Add<GuildWarChatCommandPlugIn>();
        this.Add<GuildBattleSoccerChatCommandPlugIn>();
        this.World.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] is "Lions" ? 5u : 0u;
        this.World.Servers.Answers["GetGuildAsync"] = _ => new HNMO.Interfaces.Guild { Name = "Bears" };
        this.Bob.GuildStatus = new(4, GuildPosition.GuildMaster);
        this.Admin.GuildStatus = new(5, GuildPosition.GuildMaster);
        Log(this.Bob);
        Log(this.Admin);
        Assert.That(await this.WriteAsync(this.Bob, $"{command} Cats").ConfigureAwait(false), Does.Contain("GuildNotFound"));
        await this.WriteAsync(this.Bob, $"{command} Lions").ConfigureAwait(false);
        Assert.That(Log(this.Admin), Does.StartWith($"{type} war with Bears"));
    }

    /// <inheritdoc />
    protected override void Prepare(Model.Character character)
        => character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 50) { Id = Guid.NewGuid() });
}
