// <copyright file="Batch100Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;

/// <summary>
/// Batch 100: verifies <see cref="EventChannels"/> wired into <see cref="ArcaBattleSession"/>,
/// and <see cref="MuHelperBlobCodec"/> + <see cref="MuHelperFeaturePolicy"/> wired into <see cref="UpdateMuHelperConfigurationAction"/>.
/// </summary>
[TestFixture]
internal sealed class Batch100Tests : ActionTestBase
{
    /// <summary>ArcaBattleSession publishes phase and score updates through EventChannels.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArcaBattleSessionPublishesEventChannelsAsync()
    {
        var session = new ArcaBattleSession();
        List<string> phases = [];
        List<string> scores = [];
        using var subPhase = session.Channels.Subscribe(ArcaBattleSession.PhaseChangedChannel, phases.Add);
        using var subScores = session.Channels.Subscribe(ArcaBattleSession.ScoreUpdatedChannel, scores.Add);

        session.OpenRegistration(TimeSpan.FromMinutes(10), "b100-battle");
        Assert.That(session.TryRegisterCharacter("Alice", "Dragon"), Is.True);
        Assert.That(session.TryStartBattle(new DateTime(2027, 1, 2, 21, 0, 0, DateTimeKind.Utc)), Is.True);
        session.BroadcastScores();
        await session.CompleteBattleAndPayWinnersAsync((_, _, _, _) => Task.FromResult(true)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(phases, Is.EqualTo(new[] { "registration", "battle", "ended" }));
            Assert.That(scores, Has.Count.EqualTo(1));
            Assert.That(scores[0], Does.Contain("Dragon"));
        });
    }

    /// <summary>UpdateMuHelperConfigurationAction decodes MuHelperBlobCodec envelopes and enforces MuHelperFeaturePolicy.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveDataDecodesBlobEnvelopeAndChecksFeaturePolicyAsync()
    {
        var payload = new byte[72];
        payload[0] = 0x55;
        payload[1] = 0xAA;
        var envelope = MuHelperBlobCodec.Encode(payload);

        var action = new UpdateMuHelperConfigurationAction();
        await action.SaveDataAsync(this.Player, envelope).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SelectedCharacter!.MuHelperConfiguration, Is.EqualTo(payload));
        });

        // Register MU Helper feature with both BasicSkill and HuntingRange set to VIP-only.
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MuHelperFeaturePlugIn>();
        var plugIn = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugIn.Configuration = new MuHelperConfiguration
        {
            FeatureModes = new AutoPlayFeatureModes
            {
                BasicSkill = AutoPlayFeatureMode.Vip,
                HuntingRange = AutoPlayFeatureMode.Vip,
            },
        };

        this.Views.TakeLog();
        var updatedPayload = new byte[72];
        updatedPayload[0] = 0x77;
        await action.SaveDataAsync(this.Player, MuHelperBlobCodec.Encode(updatedPayload)).ConfigureAwait(false);

        // Saved untouched for VIP expiry safety, but client view update is suppressed for non-VIP.
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SelectedCharacter!.MuHelperConfiguration, Is.EqualTo(updatedPayload));
            Assert.That(this.Views.TakeLog(), Is.Empty);
        });
    }
}