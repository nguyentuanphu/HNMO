// <copyright file="DeliverThenClearTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.Views;
using HNMO.Persistence;
using Moq;

/// <summary>
/// Verifies deliver-then-clear semantics: stopping/throwing mid-delivery never drops undelivered
/// entries and never blocks other entries.
/// </summary>
[TestFixture]
public class DeliverThenClearTests
{
    /// <summary>
    /// If delivery stops after the first offline whisper, Peek + Remove clears only the delivered one and keeps the rest.
    /// </summary>
    [Test]
    public void OfflineWhisper_StopMidDelivery_KeepsUndelivered()
    {
        var plugin = new OfflineWhisperPlugIn { Configuration = new OfflineWhisperConfiguration { FileName = string.Empty } };
        var store = plugin.GetStore();
        var now = DateTime.UtcNow;
        var receiver = "Bob_" + Guid.NewGuid().ToString("N")[..8];
        store.Add("Alice", receiver, "first", now);
        store.Add("Alice", receiver, "second", now.AddSeconds(1));

        var whispers = store.Peek(receiver, now.AddSeconds(2));
        Assert.That(whispers, Has.Count.EqualTo(2));

        var delivered = new List<OfflineWhisper>();
        try
        {
            var sent = 0;
            foreach (var whisper in whispers)
            {
                sent++;
                if (sent == 2)
                {
                    throw new InvalidOperationException("Simulated disconnect mid-delivery");
                }

                delivered.Add(whisper);
            }
        }
        catch (InvalidOperationException)
        {
            // Expected simulated failure mid-delivery.
        }
        finally
        {
            store.Remove(receiver, delivered);
        }

        var remaining = store.Peek(receiver, now.AddSeconds(5));
        Assert.That(remaining, Has.Count.EqualTo(1));
        Assert.That(remaining[0].Text, Is.EqualTo("second"));
    }

    /// <summary>
    /// TopUpMilestoneEngine PeekOwed leaves entries in place until CompleteOwed removes only the delivered reference.
    /// </summary>
    [Test]
    public void TopUpMilestone_PeekThenComplete_KeepsOtherEntries()
    {
        var config = new TopUpMilestonesConfiguration();
        var store = TopUpMilestoneStore.Open(string.Empty);
        var engine = new TopUpMilestoneEngine(config, store, enabled: true);

        var r1 = new GiftCodeOwedReward { Reference = "ref-1", Code = "step1", Zen = 100 };
        var r2 = new GiftCodeOwedReward { Reference = "ref-2", Code = "step2", Zen = 200 };
        engine.ReturnOwed("alice", [r1, r2]);

        Assert.That(engine.PeekOwed("alice"), Has.Count.EqualTo(2));
        engine.CompleteOwed("alice", "ref-1");

        var remaining = engine.PeekOwed("alice");
        Assert.That(remaining, Has.Count.EqualTo(1));
        Assert.That(remaining[0].Reference, Is.EqualTo("ref-2"));
    }

    /// <summary>
    /// GuildEngine Owed leaves entries in place until CompleteOwed removes only the delivered reference.
    /// </summary>
    [Test]
    public void GuildEngine_CompleteOwed_KeepsOtherEntries()
    {
        var config = new GuildsConfiguration();
        var store = GuildStore.Open(string.Empty);
        var engine = new GuildEngine(config, store);

        engine.AddOwed("char-1", new GuildOwedReward { Reference = "g-ref-1", Week = "2027-W01", Rank = 1, Reward = new HNMO.GameLogic.PlugIns.Missions.MissionReward { Zen = 100 } });
        engine.AddOwed("char-1", new GuildOwedReward { Reference = "g-ref-2", Week = "2027-W01", Rank = 2, Reward = new HNMO.GameLogic.PlugIns.Missions.MissionReward { Zen = 200 } });

        Assert.That(engine.Owed("char-1"), Has.Count.EqualTo(2));
        engine.CompleteOwed("char-1", "g-ref-1");

        var remaining = engine.Owed("char-1");
        Assert.That(remaining, Has.Count.EqualTo(1));
        Assert.That(remaining[0].Reference, Is.EqualTo("g-ref-2"));
    }

    /// <summary>
    /// Two concurrent GuildsPlugIn.DeliverAsync calls give the same reward only once.
    /// </summary>
    [Test]
    public async ValueTask GuildsPlugIn_ConcurrentDeliveries_GiveOnceAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Account!.LoginName = "guildtest";
        player.Money = 0;

        var plugin = new GuildsPlugIn { Configuration = new GuildsConfiguration { FileName = string.Empty } };
        var engine = plugin.GetEngine();
        var charId = player.SelectedCharacter.Id.ToString();
        engine.AddOwed(charId, new GuildOwedReward
        {
            Reference = "guild-concurrent-" + Guid.NewGuid().ToString("N"),
            Week = "2027-W01",
            Rank = 1,
            Reward = new HNMO.GameLogic.PlugIns.Missions.MissionReward { Zen = 5000 },
        });

        var committedOps = new HashSet<Guid>();
        plugin.CommitForTests = (p, req) =>
        {
            if (!committedOps.Add(req.OperationId))
            {
                return ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.AlreadyCommitted);
            }

            return ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Committed);
        };

        var results = await Task.WhenAll(
            plugin.DeliverAsync(player).AsTask(),
            plugin.DeliverAsync(player).AsTask()).ConfigureAwait(false);

        Assert.That(results.Sum(r => r.Given), Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(5000));
        Assert.That(engine.Owed(charId), Is.Empty);
    }

    /// <summary>
    /// If the server stops after committing goods (before CompleteOwed), the next delivery does not give the Zen again.
    /// </summary>
    [Test]
    public async ValueTask GuildsPlugIn_StopAfterCommitBeforeClear_GivesNothingMoreAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Account!.LoginName = "guildtest";
        player.Money = 0;

        var plugin = new GuildsPlugIn { Configuration = new GuildsConfiguration { FileName = string.Empty } };
        var engine = plugin.GetEngine();
        var charId = player.SelectedCharacter.Id.ToString();
        var reference = "guild-stop-" + Guid.NewGuid().ToString("N");
        engine.AddOwed(charId, new GuildOwedReward
        {
            Reference = reference,
            Week = "2027-W01",
            Rank = 1,
            Reward = new HNMO.GameLogic.PlugIns.Missions.MissionReward { Zen = 7777 },
        });

        // First attempt commits the AssetOperation proof to persistence, then simulates a crash before CompleteOwed.
        var opId = HNMO.GameLogic.PlugIns.Escrow.EscrowContractsPlugIn.DeterministicOperationId($"giftcode:goods:{reference}");
        var op = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.AssetOperation>();
        op.Id = opId;
        op.AccountId = player.Account!.GetId();
        op.Kind = "giftcode.goods";
        op.PayloadHash = "test";
        op.Source = "game";
        op.CreatedAt = DateTime.UtcNow;
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        // Now deliver again while the reward is still in Owed: proof exists in DB so Zen is NOT given a second time.
        var (given, left) = await plugin.DeliverAsync(player).ConfigureAwait(false);
        Assert.That(given, Is.EqualTo(1));
        Assert.That(left, Is.EqualTo(0));
        Assert.That(player.Money, Is.EqualTo(0));
        Assert.That(engine.Owed(charId), Is.Empty);
    }
}
