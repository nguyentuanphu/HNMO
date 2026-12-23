// <copyright file="PartyLogoutTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Tests what happens to the party when a member leaves the game, with and without the automatic rejoin.
/// </summary>
[TestFixture]
public class PartyLogoutTest
{
    /// <summary>
    /// The place of a member which leaves the game is only kept when the automatic rejoin is on. Without it, nobody
    /// could take that place again, and it stayed occupied as long as the party existed.
    /// </summary>
    /// <param name="isAutoRejoinActive">If set to <c>true</c>, the automatic rejoin is on.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask PlaceIsOnlyKeptWithAutoRejoinAsync(bool isAutoRejoinActive)
    {
        var gameContext = CreateGameContext(isAutoRejoinActive);
        var master = await CreateMemberAsync(gameContext, "Master").ConfigureAwait(false);
        var member = await CreateMemberAsync(gameContext, "Member").ConfigureAwait(false);
        var other = await CreateMemberAsync(gameContext, "Other").ConfigureAwait(false);
        var party = gameContext.PartyManager.CreateParty();
        await party.AddAsync(master).ConfigureAwait(false);
        await party.AddAsync(member).ConfigureAwait(false);
        await party.AddAsync(other).ConfigureAwait(false);
        var character = member.SelectedCharacter;

        await member.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(member.Party, Is.Null);
            Assert.That(party.PartyList.Select(m => m.Name), Is.EqualTo(isAutoRejoinActive ? ["Master", "Member", "Other"] : new[] { "Master", "Other" }));
            Assert.That(party.PartyList.OfType<OfflinePartyMember>().Count(), Is.EqualTo(isAutoRejoinActive ? 1 : 0));
        });

        var returned = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await returned.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await returned.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        Assert.That(party.PartyList, Has.Count.EqualTo(isAutoRejoinActive ? 3 : 2));
    }

    /// <summary>
    /// Without the automatic rejoin, a party of two ends when one of them leaves the game, and the next member leads
    /// the party when its master leaves.
    /// </summary>
    [Test]
    public async ValueTask PartyGoesOnOrEndsWithoutAutoRejoinAsync()
    {
        var gameContext = CreateGameContext(false);
        var master = await CreateMemberAsync(gameContext, "Master").ConfigureAwait(false);
        var member = await CreateMemberAsync(gameContext, "Member").ConfigureAwait(false);
        var other = await CreateMemberAsync(gameContext, "Other").ConfigureAwait(false);
        var party = gameContext.PartyManager.CreateParty();
        await party.AddAsync(master).ConfigureAwait(false);
        await party.AddAsync(member).ConfigureAwait(false);
        await party.AddAsync(other).ConfigureAwait(false);

        await master.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(party.PartyMaster, Is.SameAs(member));

        await member.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(other.Party, Is.Null);
    }

    private static IGameContext CreateGameContext(bool isAutoRejoinActive)
    {
        return GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(PartyAutoRejoinPlugIn).GUID, IsActive = isAutoRejoinActive },
        ]);
    }

    private static async ValueTask<Player> CreateMemberAsync(IGameContext gameContext, string name)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.Name = name;
        return player;
    }
}
