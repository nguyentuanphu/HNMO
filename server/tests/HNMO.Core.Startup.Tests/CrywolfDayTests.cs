// <copyright file="CrywolfDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>The fortress of Crywolf through the real port and with the real rows.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class CrywolfDayTests
{
    private const string Knight = "quest3Dk";
    private const string Elf = "test400Elf";

    /// <summary>An elf holds an altar until a knight has beaten Balgass. The victory is stored.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the client's version at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    public async Task CrywolfAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        await using var elfClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        await using var knightClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        var elf = await EnterAsync(realm, elfClient, "test400", Elf).ConfigureAwait(false);
        var knight = await EnterAsync(realm, knightClient, "quest3", Knight).ConfigureAwait(false);
        EventSteps.Strengthen(elf);
        EventSteps.Strengthen(knight, 200_000);

        // Several Dark Elves together can stun a single player without an end.
        knight.Attributes!.AddElement(new SimpleElement(-1000, AggregateType.AddRaw), Stats.IsStunned);
        await CrywolfSteps.EnterFortressAsync(elfClient, elf).ConfigureAwait(false);
        await CrywolfSteps.EnterFortressAsync(knightClient, knight).ConfigureAwait(false);
        await CrywolfSteps.DefendAsync((elfClient, elf), (knightClient, knight)).ConfigureAwait(false);
        using (var context = elf.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(CrywolfData), false))
        {
            var data = (await context.GetAsync<CrywolfData>().ConfigureAwait(false)).Single();
            Assert.That((data.IsOccupied, data.IsWarRunning, data.LastBattleEnd is not null), Is.EqualTo((false, false, true)));
        }

        await LeaveAsync(elfClient, realm, Elf).ConfigureAwait(false);
        await LeaveAsync(knightClient, realm, Knight).ConfigureAwait(false);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        CheckProblems(extensions);
    }
}
