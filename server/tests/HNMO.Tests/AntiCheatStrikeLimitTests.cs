// <copyright file="AntiCheatStrikeLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.Views;
using HNMO.Integrity;
using HNMO.Interfaces;
using Moq;

/// <summary>
/// The anti-cheat strike limit (<see cref="AntiCheatConfiguration.StrikesBeforeDisconnect"/>) only logs (owner decision
/// 5 Dec 2026): reaching it writes the anti-cheat log, the Activity Log and a message to the GMs online, and the player
/// stays connected.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AntiCheatStrikeLimitTests
{
    private const int Limit = 3;

    private string _auditFile = null!;
    private string _activityFile = null!;

    /// <summary>Uses files of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._auditFile = Path.Combine(Path.GetTempPath(), $"hnmo-ac-limit-{Guid.NewGuid():N}.json");
        this._activityFile = Path.Combine(Path.GetTempPath(), $"hnmo-ac-limit-activity-{Guid.NewGuid():N}.json");
        ActivityLogStore.ResetForTests();
    }

    /// <summary>Deletes the files.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        ActivityLogStore.ResetForTests();
        foreach (var file in new[] { this._auditFile, this._activityFile })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>
    /// Too-fast attacks past the limit: every too-fast attack is still dropped (soft), but nobody is disconnected or
    /// rejected; the strikes at and over the limit are logged as such, and the crossing is told once to the Activity Log
    /// and to the GMs online.
    /// </summary>
    /// <param name="hasAlerts">Whether the host has the alerts; without them the attacks are still dropped and written down.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ReachingTheStrikeLimitOnlyLogsAsync(bool hasAlerts)
    {
        HostFeatureSource.Use(now => new HostFeatureRules(hasAlerts, null, now));
        var context = GameContextTestHelper.CreateGameContext();
        ((GameContext)context).StopPeriodicTasks();
        ActivityLogPlugIn.Get(context)!.Configuration = new() { FileName = this._activityFile };
        Assert.That(ActivityLogPlugIn.Get(context)?.Configuration?.FileName, Is.EqualTo(this._activityFile), "the Activity Log of this test is the active one");
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "FastHands";
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(0, AggregateType.AddRaw), Stats.AttackSpeed);
        await ((GameContext)context).AddPlayerAsync(player).ConfigureAwait(false);

        var gm = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        gm.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await ((GameContext)context).AddPlayerAsync(gm).ConfigureAwait(false);
        var gmMessages = new List<string>();
        Mock.Get(gm.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(m => m.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback<string, MessageType>((text, _) => gmMessages.Add(text))
            .Returns(ValueTask.CompletedTask);

        var clock = new StepClock();
        var plugIn = new AntiCheatPlugIn(clock)
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._auditFile,
                BaseMinAttackIntervalMs = 400,
                MinimumAttackIntervalFloorMs = 80,
                LatencyToleranceFactor = 1.0,
                EnableAttackFrequencyCheck = true,
                EnableHitHackAgilityCheck = false,
                StrikesBeforeDisconnect = Limit,
                StrikeWindowMinutes = 10,
            },
        };

        var severities = new List<SpeedHackViolationSeverity>();
        for (var attack = 0; attack < Limit + 3; attack++)
        {
            var args = new SpeedHackCheckEventArgs();
            await plugIn.AttackCheatCheckAsync(player, null, args).ConfigureAwait(false);
            severities.Add(args.Severity);
            clock.Advance(10);
        }

        Assert.That(severities[0], Is.EqualTo(SpeedHackViolationSeverity.None), "the first attack has nothing to compare with");
        Assert.That(severities.Skip(1), Is.All.EqualTo(SpeedHackViolationSeverity.Soft), "too-fast attacks are dropped, never rejected as a hard violation");
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld), "the player stays connected");

        var audit = AntiCheatAuditStore.Open(this._auditFile).ListRecent();
        Assert.That(audit.Select(e => e.ActionTaken), Has.None.EqualTo("Disconnected"));
        Assert.That(audit.Count(e => e.ActionTaken == AntiCheatEngine.OverThresholdAction), Is.EqualTo(3), "strikes 3, 4 and 5 are over the limit");
        Assert.That(audit.Count(e => e.ActionTaken == AntiCheatEngine.LoggedOnlyAction), Is.EqualTo(Limit - 1));

        Assert.That(gmMessages.Count(m => m.Contains("FastHands", StringComparison.Ordinal)), Is.EqualTo(hasAlerts ? 1 : 0), "the GMs are told once per crossing");
        Assert.That(gmMessages.Where(m => m.Contains("FastHands", StringComparison.Ordinal)), Is.All.Contains("not disconnected"));

        Assert.That(ActivityLogStore.Open(this._activityFile).FlushPending(), Is.EqualTo(1), "one Activity Log entry");
        ActivityLogStore.ResetForTests();
        var activity = ActivityLogStore.Open(this._activityFile).Query(new ActivityLogQuery { Kind = ActivityKind.Administration, MaxResults = 20 });
        Assert.That(activity.Count(e => e.PartnerCharacter == "Anti-cheat" && e.Character == "FastHands"), Is.EqualTo(1));
        await ((GameContext)context).DisposeAsync().ConfigureAwait(false);
    }

    private sealed class StepClock : TimeProvider
    {
        private long _milliseconds = 1_000;

        public override long TimestampFrequency => 1_000;

        public override long GetTimestamp() => this._milliseconds;

        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(this._milliseconds);

        public void Advance(long milliseconds) => this._milliseconds += milliseconds;
    }
}
