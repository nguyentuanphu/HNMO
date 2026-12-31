// <copyright file="Batch54Group2AShutdownTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Reflection;
using HNMO.GameLogic;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;

/// <summary>Deterministic regression tests for Batch #54 Group 2A Item 9 (server shutdown save-failure reporting).</summary>
[TestFixture]
internal sealed class Batch54Group2AShutdownTests : GameServerTestBase
{
    /// <summary>
    /// Item 9: Server shutdown names every player whose final disconnect save failed, including the exact failure count,
    /// in both the returned report and the error log.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item9_ShutdownWithReportNamesFailedPlayersAndLogsCountAsync()
    {
        var created = 0;
        this.World.PersistenceContextProvider = SelectiveFailProvider.Create(contextIndex => contextIndex == 2, () => ++created);
        var server = this.CreateServer(this.CreateDefinition(5));
        await using var ds = server.ConfigureAwait(false);
        var listener = new FakeListener(this.Events);
        server.AddListener(listener);

        await server.StartAsync().ConfigureAwait(false);
        var (goodPlayer, _) = await this.JoinOnAsync(server, listener, "GoodHero", "goodacc").ConfigureAwait(false);
        var (badPlayer, _) = await this.JoinOnAsync(server, listener, "BadHero", "badacc").ConfigureAwait(false);
        Assert.That(goodPlayer, Is.Not.Null);
        Assert.That(badPlayer, Is.Not.Null);

        var failed = await server.ShutdownWithReportAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(failed, Is.EqualTo(new[] { "BadHero" }));
            Assert.That(server.FailedShutdownSaves, Is.EqualTo(new[] { "BadHero" }));
            Assert.That(
                this.World.Logger.Messages.Any(m => m.Contains("1", StringComparison.Ordinal)
                    && m.Contains("BadHero", StringComparison.Ordinal)
                    && !m.Contains("GoodHero", StringComparison.Ordinal)),
                Is.True,
                "Expected error log containing failed count (1) and player name (BadHero).");
        });
    }

    private async Task<(Player Player, ServerViews Views)> JoinOnAsync(GameServer server, FakeListener listener, string name, string loginName)
    {
        var views = new ServerViews();
        var player = new Player(server.Context, views);
        await listener.ConnectAsync(player).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = loginName, LanguageIsoCode = "en" };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var character = this.World.Character();
        character.Name = name;
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        views.TakeLog();
        return (player, views);
    }

    private class SelectiveFailProvider : DispatchProxy
    {
        private InMemoryPersistenceContextProvider _inner = null!;
        private Func<int, bool> _shouldFail = null!;
        private Func<int> _nextIndex = null!;

        public static IPersistenceContextProvider Create(Func<int, bool> shouldFail, Func<int> nextIndex)
        {
            var proxy = Create<IPersistenceContextProvider, SelectiveFailProvider>();
            var instance = (SelectiveFailProvider)(object)proxy;
            instance._inner = new InMemoryPersistenceContextProvider();
            instance._shouldFail = shouldFail;
            instance._nextIndex = nextIndex;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
            {
                var innerCtx = (IPlayerContext)targetMethod.Invoke(this._inner, args)!;
                var failThis = this._shouldFail(this._nextIndex());
                return SelectiveFailContext.Wrap(innerCtx, failThis);
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }

    private class SelectiveFailContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private bool _shouldFail;

        public static IPlayerContext Wrap(IPlayerContext inner, bool shouldFail)
        {
            var proxy = Create<IPlayerContext, SelectiveFailContext>();
            var instance = (SelectiveFailContext)(object)proxy;
            instance._inner = inner;
            instance._shouldFail = shouldFail;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync) && this._shouldFail)
            {
                return new ValueTask<bool>(false);
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
