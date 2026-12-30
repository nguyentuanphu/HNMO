// <copyright file="TalkToNextNpcTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.NPC;
using Moq;

/// <summary>
/// A player can talk to an NPC although the game never told that the window of the previous one is gone.
/// </summary>
[TestFixture]
public class TalkToNextNpcTest
{
    /// <summary>The next NPC answers, and so does the same one again.</summary>
    /// <param name="previous">The window of the NPC whose dialog is still open for the server.</param>
    /// <returns>The task.</returns>
    [TestCase(NpcWindow.NpcDialog)]
    [TestCase(NpcWindow.Lahap)]
    [TestCase(NpcWindow.VaultStorage)]
    [TestCase(NpcWindow.ChaosMachine)]
    public async Task NextNpcAnswersAsync(NpcWindow previous)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var vault = new Mock<ItemStorage>();
        vault.Setup(storage => storage.Items).Returns(new List<Item>());
        Mock.Get(player.Account!).Setup(account => account.Vault).Returns(vault.Object);
        var first = CreateNpc(previous);
        var next = CreateNpc(NpcWindow.BloodCastle);
        var action = new TalkNpcAction();

        await action.TalkToNpcAsync(player, first).ConfigureAwait(false);
        Assert.That(player.OpenedNpc, Is.SameAs(first));
        await action.TalkToNpcAsync(player, next).ConfigureAwait(false);
        await action.TalkToNpcAsync(player, next).ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.SameAs(next));
        Assert.That(player.Vault, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IOpenNpcWindowPlugIn>()!).Verify(view => view.OpenNpcWindowAsync(NpcWindow.BloodCastle), Times.Exactly(2));
    }

    /// <summary>A trade isn't ended by a click on an NPC.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TradeGoesOnAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);

        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(NpcWindow.BloodCastle)).ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
    }

    private static NonPlayerCharacter CreateNpc(NpcWindow window)
        => new(null!, new HNMO.Persistence.BasicModel.MonsterDefinition { NpcWindow = window }, null!);
}
