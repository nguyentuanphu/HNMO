// <copyright file="Track1PersistentStoresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;

/// <summary>Tests restart-persistent <see cref="AccountBlocks"/>, <see cref="GiftItemRegistry"/>, and <see cref="LoginRules"/> lockout.</summary>
[TestFixture]
internal sealed class Track1PersistentStoresTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates a fresh temp directory for each test.</summary>
    [SetUp]
    public void CreateTempDir()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-track1-gl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes temporary files after each test.</summary>
    [TearDown]
    public void CleanupTempDir()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Bans, mutes, removals, and deleted-account marks survive recreating AccountBlocks against the same state file.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountBlocksSurvivesRestartAsync()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var store = new HnmoStateStore();

        var first = new AccountBlocks(store, statePath);
        var shortBan = new AccountBlock("Short", "Ngắn", "gm", now.AddHours(1)) { Kind = BlockKind.Account };
        var permBan = new AccountBlock("Perm", "Vĩnh viễn", "gm", null) { Kind = BlockKind.Account };
        var mute = new AccountBlock("Muted", "Cấm chat", "gm", now.AddMinutes(30)) { Kind = BlockKind.AccountMute };

        await first.AddRecordAsync("alice", shortBan, now).ConfigureAwait(false);
        await first.AddRecordAsync("alice", permBan, now).ConfigureAwait(false);
        await first.AddRecordAsync("bob", mute, now).ConfigureAwait(false);
        await first.MarkDeletedAsync("ghost").ConfigureAwait(false);

        // Fresh instance simulates server restart.
        var second = new AccountBlocks(store, statePath);
        Assert.That(await second.GetLongestActiveBlockAsync(BlockKind.Account, "alice", now).ConfigureAwait(false), Is.EqualTo(permBan));
        Assert.That(await second.GetActiveBlocksAsync(BlockKind.Account, "ALICE", now).ConfigureAwait(false), Has.Count.EqualTo(2));
        Assert.That(await second.GetMuteAsync("bob", null, now).ConfigureAwait(false), Is.EqualTo(mute));
        Assert.That(await second.IsDeletedAsync("GHOST").ConfigureAwait(false), Is.True);
        Assert.That(await second.IsDeletedAsync("alice").ConfigureAwait(false), Is.False);

        await second.RemoveAsync(BlockKind.Account, "alice", permBan).ConfigureAwait(false);
        var third = new AccountBlocks(store, statePath);
        Assert.That(await third.GetLongestActiveBlockAsync(BlockKind.Account, "alice", now).ConfigureAwait(false), Is.EqualTo(shortBan));
    }

    /// <summary>Gift-bound item serials and unbind mutations survive recreating GiftItemRegistry against the same state file.</summary>
    [Test]
    public void GiftItemRegistrySurvivesRestart()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new HnmoStateStore();
        var boundSerial = Guid.NewGuid();
        var unboundSerial = Guid.NewGuid();

        var first = new GiftItemRegistry(store, statePath);
        first.MarkBound(boundSerial);
        first.MarkBound(unboundSerial);

        var second = new GiftItemRegistry(store, statePath);
        Assert.That(second.IsBound(boundSerial), Is.True);
        Assert.That(second.IsBound(unboundSerial), Is.True);

        var item = new Item { Serial = unboundSerial };
        Assert.That(second.TryUnbind(item), Is.True);

        var third = new GiftItemRegistry(store, statePath);
        Assert.That(third.IsBound(boundSerial), Is.True);
        Assert.That(third.IsBound(unboundSerial), Is.False);
    }

    /// <summary>LoginRules locks an account after consecutive failures, survives restart, expires on schedule, and resets on success.</summary>
    [Test]
    public void LoginRulesLocksOutAndSurvivesRestart()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new HnmoStateStore();
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var rules = new LoginRules(maxFailures: 5, lockoutDuration: TimeSpan.FromMinutes(15), timeProvider: clock, stateStore: store, fileName: statePath);

        for (var i = 0; i < 4; i++)
        {
            rules.RecordAttempt(null!, "Alice", isRight: false);
            Assert.That(rules.IsLocked(null!, "alice"), Is.False);
        }

        rules.RecordAttempt(null!, "alice", isRight: false);
        Assert.That(rules.IsLocked(null!, "ALICE"), Is.True);
        Assert.That(rules.IsLocked(null!, "bob"), Is.False);

        // Restart preserves active lockout.
        var restarted = new LoginRules(maxFailures: 5, lockoutDuration: TimeSpan.FromMinutes(15), timeProvider: clock, stateStore: store, fileName: statePath);
        Assert.That(restarted.IsLocked(null!, "alice"), Is.True);

        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.That(restarted.IsLocked(null!, "alice"), Is.True);

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.That(restarted.IsLocked(null!, "alice"), Is.False);

        // Failures before a successful login are cleared.
        restarted.RecordAttempt(null!, "alice", isRight: false);
        restarted.RecordAttempt(null!, "alice", isRight: false);
        restarted.RecordAttempt(null!, "alice", isRight: true);
        for (var i = 0; i < 4; i++)
        {
            restarted.RecordAttempt(null!, "alice", isRight: false);
        }

        Assert.That(restarted.IsLocked(null!, "alice"), Is.False);
    }

    /// <summary>LoginAction refuses the correct password while LoginRules reports a lockout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginActionEnforcesLoginRulesLockoutAsync()
    {
        var world = new PlayerWorld();
        world.Servers.Answers[nameof(HNMO.Interfaces.ILoginServer.TryLoginAsync)] = _ => true;
        var rules = new LoginRules(maxFailures: 3, lockoutDuration: TimeSpan.FromMinutes(10));
        world.LoginRules = rules;

        using (var context = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration))
        {
            var account = context.CreateNew<Account>();
            account.LoginName = "lockeduser";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret123");
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        for (var i = 0; i < 3; i++)
        {
            var views = new PlayerViews();
            var player = new Player(world, views);
            await using var _ = player.ConfigureAwait(false);
            views.Player = player;
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await new LoginAction().LoginAsync(player, "lockeduser", "wrong").ConfigureAwait(false);
            Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.InvalidPassword}" }));
        }

        var lockedViews = new PlayerViews();
        var lockedPlayer = new Player(world, lockedViews);
        await using var __ = lockedPlayer.ConfigureAwait(false);
        lockedViews.Player = lockedPlayer;
        await lockedPlayer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginAsync(lockedPlayer, "lockeduser", "secret123").ConfigureAwait(false);
        Assert.That(lockedViews.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.ConnectionClosed3Fails}" }));
    }

    private sealed class TestTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }
}
