// <copyright file="GensHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests for the packets about the gens.</summary>
[TestFixture]
internal class GensHandlerTests : HandlerTestBase
{
    /// <summary>Everything which the client can ask. The rewards are only for good ranks.</summary>
    [Test]
    public async Task RequestsAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.Attributes![Stats.Level] = 50;
        await this.TalkAsync(NpcWindow.NpcDialog, 544).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 F8 01").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync("C1 F8 01 01").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync("C1 F8 01 03").ConfigureAwait(false), Is.Empty);
        Assert.That(this.Player.GensMember, Is.Null);

        Assert.That((await this.SendAsync("C1 F8 01 02").ConfigureAwait(false)).First(), Is.EqualTo(Hex("C1 06 F8 02 00 02")));
        Assert.That(this.Player.GensMember!.Gens, Is.EqualTo(GensType.Vanert));
        Assert.That((await this.SendAsync("C1 F8 0B").ConfigureAwait(false)).Single().Skip(2).Take(3), Is.EqualTo(Hex("F8 07 02")));
        this.World.Clock.Advance((new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc) - this.World.Clock.UtcNow).TotalMilliseconds);
        Assert.That(await this.SendAsync("C1 F8 09").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync("C1 F8 09 01").ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 05 F8 0A 05") }));
        Assert.That(await this.SendAsync("C1 F8 09 02").ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 05 F8 0A 02") }));
        Assert.That((await this.SendAsync("C1 F8 03").ConfigureAwait(false)).First(), Is.EqualTo(Hex("C1 05 F8 04 00")));
        Assert.That(this.Player.GensMember.Gens, Is.EqualTo(GensType.None));
    }
}
