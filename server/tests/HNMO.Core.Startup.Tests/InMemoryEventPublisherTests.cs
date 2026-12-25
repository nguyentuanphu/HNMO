// <copyright file="InMemoryEventPublisherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;

/// <summary>Tests for <see cref="InMemoryEventPublisher"/>.</summary>
[TestFixture]
internal sealed class InMemoryEventPublisherTests
{
    private static readonly Guid Character = new("11111111-0000-0000-0000-000000000000");

    private readonly List<string> _log = [];
    private readonly TestLogger<InMemoryEventPublisher> _logger = new();
    private OtherServers _others = null!;

    /// <summary>Makes the other servers.</summary>
    [SetUp]
    public void SetUp()
    {
        this._log.Clear();
        this._logger.Errors.Clear();
        this._others = OtherServers.Create();
    }

    /// <summary>The friend server and the guild server get to know who comes and goes; the guild server only the members of a guild.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayersAsync()
    {
        var publisher = this.Create([]);
        await publisher.PlayerEnteredGameAsync(2, Character, "A").ConfigureAwait(false);
        Assert.That(this._others.TakeLog(), Is.EqualTo(new[] { $"PlayerEnteredGameAsync 2 {Character} A", $"PlayerEnteredGameAsync {Character} A 2" }));
        await publisher.PlayerLeftGameAsync(2, Character, "A").ConfigureAwait(false);
        Assert.That(this._others.TakeLog(), Is.EqualTo(new[] { $"PlayerLeftGameAsync {Character} A" }));
        await publisher.PlayerLeftGameAsync(2, Character, "A", 7).ConfigureAwait(false);
        Assert.That(this._others.TakeLog(), Is.EqualTo(new[] { $"PlayerLeftGameAsync {Character} A", $"GuildMemberLeftGameAsync 7 {Character} 2" }));
    }

    /// <summary>An error of the friend server doesn't keep it from the guild server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ErrorOfTheFriendServerAsync()
    {
        this._others.Answers["PlayerLeftGameAsync"] = _ => throw new InvalidOperationException();
        await this.Create([]).PlayerLeftGameAsync(2, Character, "A", 7).ConfigureAwait(false);
        Assert.That(this._others.TakeLog(), Has.Length.EqualTo(2));
        Assert.That(this._logger.Errors, Has.Count.EqualTo(1));
    }

    /// <summary>Messages go to all game servers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MessagesAsync()
    {
        var publisher = this.Create([], false, false);
        await publisher.GuildMessageAsync(5, "A", "hi").ConfigureAwait(false);
        await publisher.AllianceMessageAsync(6, "B", "ho").ConfigureAwait(false);
        await publisher.WorldChatMessageAsync("C", "hey").ConfigureAwait(false);
        await publisher.PlayerAlreadyLoggedInAsync(1, "login").ConfigureAwait(false);
        string[] calls = ["GuildChatMessageAsync 5 A hi", "AllianceChatMessageAsync 6 B ho", "WorldChatMessageAsync C hey", "PlayerAlreadyLoggedInAsync 1 login"];
        Assert.That(this._log, Is.EqualTo(calls.SelectMany(x => new[] { $"0: {x}", $"1: {x}" })));
    }

    /// <summary>A listener with an error doesn't keep an event from the others (EVT-01).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EventsAsync()
    {
        var delivered = new List<string>();
        var listeners = Cases.Input("EVT-01").Texts("listeners").Select(x => new Listener(x, delivered));
        var bossKilled = new BossKilledEvent(1, DateTime.UnixEpoch, "A", "B", "C");
        await this.Create(listeners).GameEventAsync(bossKilled).ConfigureAwait(false);
        Assert.That(delivered, Is.EqualTo(Cases.Expected("EVT-01").Texts("deliveredTo")));
        Assert.That(this._logger.Errors, Has.Count.EqualTo(1));
    }

    /// <summary>The servers are asked until one had the offline player (EVT-02).</summary>
    /// <param name="name">The case.</param>
    /// <returns>The task.</returns>
    [TestCase("found")]
    [TestCase("missing")]
    public async Task OfflinePlayerAsync(string name)
    {
        var (input, expected) = (Cases.Input("EVT-02"), Cases.Expected("EVT-02"));
        bool[] answers = [.. input.GetProperty($"{name}CaseServerResponses").EnumerateArray().Select(x => x.GetBoolean())];
        Assert.That(await this.Create([], answers).StopOfflineSessionAsync(3, "login").ConfigureAwait(false), Is.EqualTo(expected.GetProperty($"{name}CaseReturn").GetBoolean()));
        Assert.That(this._log, Is.EqualTo(Enumerable.Range(0, expected.GetProperty($"{name}CaseServersQueried").GetInt32()).Select(x => $"{x}: StopOfflineSessionAsync login")));
    }

    private InMemoryEventPublisher Create(IEnumerable<IGameEventListener> listeners, params bool[] answers)
    {
        var servers = new Dictionary<int, IGameServer>();
        for (var i = answers.Length - 1; i >= 0; i--)
        {
            var (server, answer) = (FakeServer<IFakeGameServer>.Make(i, this._log), answers[i]);
            server.Answer = () => answer;
            servers.Add(i, server.Server);
        }

        return new(servers, this._others.Friends, this._others.Guilds, listeners, this._logger);
    }

    private sealed class Listener(string name, List<string> delivered) : IGameEventListener
    {
        public ValueTask OnGameEventAsync(GameEvent gameEvent)
        {
            if (name == "listener-throws")
            {
                throw new InvalidOperationException();
            }

            delivered.Add(name);
            return default;
        }
    }
}
