// <copyright file="BotResetRestartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Bots;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Verifies N87: a one-shot <see cref="BotConfiguration.ResetBots"/> persists <c>false</c> BEFORE deleting
/// (aborting with zero deletions if persistence fails), clears the flag even when some accounts refuse to delete,
/// and records the failed accounts so subsequent restarts never wipe bot levels and resets again.
/// </summary>
[TestFixture]
public sealed class BotResetRestartTests
{
    [Test]
    public async ValueTask ThreeStarts_OneAccountRefuses_OnlyFirstStartResetsAndKeepsLevelsAfterAsync()
    {
        var persistedResetFlag = true;
        var deleteCalls = 0;
        var botLevels = new Dictionary<string, (int Level, int Resets)>
        {
            ["bot_ok"] = (320, 4),
            ["bot_stuck"] = (280, 2),
        };

        for (var start = 1; start <= 3; start++)
        {
            var cfg = new BotConfiguration { ResetBots = persistedResetFlag, NumberOfAccounts = 2 };
            if (cfg.ResetBots)
            {
                await BotFeaturePlugIn.ExecuteOneShotResetAsync(
                    cfg,
                    () =>
                    {
                        persistedResetFlag = false;
                        return ValueTask.FromResult(true);
                    },
                    () =>
                    {
                        deleteCalls++;
                        botLevels["bot_ok"] = (1, 0); // recreated on start 1
                        return ValueTask.FromResult(new BotGenerator.DeleteAllBotsResult(1, ["bot_stuck"]));
                    },
                    NullLogger.Instance).ConfigureAwait(false);
            }

            if (start == 1)
            {
                // Bots level up between start 1 and start 2.
                botLevels["bot_ok"] = (150, 1);
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(persistedResetFlag, Is.False);
            Assert.That(deleteCalls, Is.EqualTo(1));
            Assert.That(botLevels["bot_ok"], Is.EqualTo((150, 1)));
            Assert.That(botLevels["bot_stuck"], Is.EqualTo((280, 2)));
            Assert.That(BotFeaturePlugIn.LastResetFailedAccounts, Is.EqualTo(new[] { "bot_stuck" }));
        });
    }

    [Test]
    public async ValueTask WhenPersistResetOffFails_NothingIsDeletedAsync()
    {
        var cfg = new BotConfiguration { ResetBots = true, NumberOfAccounts = 2 };
        var deleted = false;

        await BotFeaturePlugIn.ExecuteOneShotResetAsync(
            cfg,
            () => ValueTask.FromResult(false),
            () =>
            {
                deleted = true;
                return ValueTask.FromResult(new BotGenerator.DeleteAllBotsResult(2, []));
            },
            NullLogger.Instance).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.False);
            Assert.That(cfg.ResetBots, Is.True);
        });
    }

    [Test]
    public async ValueTask Purge_OneAccountRefuses_SwitchesOffOnceAndDoesNotRetryAsync()
    {
        var cfg = new BotConfiguration { Enabled = true, PurgeBots = true, ResetBots = true };
        var deleteCalls = 0;

        await BotFeaturePlugIn.ExecuteOneShotPurgeAsync(
            cfg,
            () => ValueTask.FromResult(true),
            () =>
            {
                deleteCalls++;
                return ValueTask.FromResult(new BotGenerator.DeleteAllBotsResult(1, ["bot_stuck"]));
            },
            NullLogger.Instance).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(deleteCalls, Is.EqualTo(1));
            Assert.That(cfg.Enabled, Is.False);
            Assert.That(cfg.PurgeBots, Is.False);
            Assert.That(cfg.ResetBots, Is.False);
            Assert.That(BotFeaturePlugIn.LastResetFailedAccounts, Is.EqualTo(new[] { "bot_stuck" }));
        });
    }

    [Test]
    public async ValueTask Purge_WhenPersistFails_AbortsAndRestoresFlagsAsync()
    {
        var cfg = new BotConfiguration { Enabled = true, PurgeBots = true, ResetBots = true };
        var deleted = false;

        await BotFeaturePlugIn.ExecuteOneShotPurgeAsync(
            cfg,
            () => ValueTask.FromResult(false),
            () =>
            {
                deleted = true;
                return ValueTask.FromResult(new BotGenerator.DeleteAllBotsResult(2, []));
            },
            NullLogger.Instance).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.False);
            Assert.That(cfg.Enabled, Is.True);
            Assert.That(cfg.PurgeBots, Is.True);
            Assert.That(cfg.ResetBots, Is.True);
        });
    }

    [Test]
    public async ValueTask TwoGameServers_SecondWaitsUntilFirstFinishesDeletingEvenOnFailureAsync()
    {
        const string season = "test-n87-two-servers";
        var deleteStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowDeleteFinish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cfg = new BotConfiguration { ResetBots = true, NumberOfAccounts = 2 };

        var resetTask = BotFeaturePlugIn.ExecuteOneShotResetAsync(
            cfg,
            () => ValueTask.FromResult(true),
            async () =>
            {
                deleteStarted.SetResult(true);
                await allowDeleteFinish.Task.ConfigureAwait(false);
                throw new InvalidOperationException("simulated transient failure");
            },
            NullLogger.Instance,
            season).AsTask();

        await deleteStarted.Task.ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(BotFeaturePlugIn.IsResetInProgress(season), Is.True);
        });

        allowDeleteFinish.SetResult(true);
        try
        {
            await resetTask.ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Expected simulated failure; barrier must still clear so server 2 can proceed.
        }

        Assert.That(BotFeaturePlugIn.IsResetInProgress(season), Is.False);
    }

    [Test]
    public async ValueTask LastResetFailedAccounts_AreScopedPerSeasonAsync()
    {
        await BotFeaturePlugIn.ExecuteOneShotResetAsync(
            new BotConfiguration { ResetBots = true },
            () => ValueTask.FromResult(true),
            () => ValueTask.FromResult(new BotGenerator.DeleteAllBotsResult(1, ["s6_stuck"])),
            NullLogger.Instance,
            "season-a").ConfigureAwait(false);

        await BotFeaturePlugIn.ExecuteOneShotResetAsync(
            new BotConfiguration { ResetBots = true },
            () => ValueTask.FromResult(true),
            () => ValueTask.FromResult(new BotGenerator.DeleteAllBotsResult(1, ["s9_stuck"])),
            NullLogger.Instance,
            "season-b").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(BotFeaturePlugIn.GetLastResetFailedAccounts("season-a"), Is.EqualTo(new[] { "s6_stuck" }));
            Assert.That(BotFeaturePlugIn.GetLastResetFailedAccounts("season-b"), Is.EqualTo(new[] { "s9_stuck" }));
        });
    }
}
