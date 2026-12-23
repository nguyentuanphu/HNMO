// <copyright file="IncreaseStatsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Characters;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for free points and for what the client keeps.</summary>
[TestFixture]
internal sealed class IncreaseStatsTests
{
    /// <summary>CHAR-STAT-UP-001 of the vectors, and other amounts: free points, the maximum and the kind of the stat limit them.</summary>
    /// <param name="requested">The requested points.</param>
    /// <param name="free">The free points.</param>
    /// <param name="maximum">The highest value, if there is one.</param>
    /// <param name="isIncreasable">Whether players can raise it.</param>
    /// <param name="added">The points which are added.</param>
    [TestCase(500, 120, 65535, true, 120)]
    [TestCase(1, 120, 65535, true, 1)]
    [TestCase(500, 500, 1010, true, 10)]
    [TestCase(1, 5, 1000, true, 0)]
    [TestCase(65535, 65535, null, true, 65535)]
    [TestCase(1, 0, 65535, true, 0)]
    [TestCase(0, 5, 65535, true, 0)]
    [TestCase(1, 5, 65535, false, 0)]
    public async Task IncreaseAsync(int requested, int free, int? maximum, bool isIncreasable, int added)
    {
        var world = new PlayerWorld();
        var energy = new Model.AttributeDefinition { Id = Stats.BaseEnergy.Id, Designation = "Energy", MaximumValue = maximum };
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(energy, 10, isIncreasable) { Id = Guid.NewGuid() });
        var character = world.Character();
        character.LevelUpPoints = free;
        character.Attributes.Add(new Model.StatAttribute(energy, 1000) { Id = Guid.NewGuid() });
        var (player, views) = await world.EnterAsync(character).ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new IncreaseStatsAction().IncreaseStatsAsync(player, Stats.BaseEnergy, (ushort)requested).ConfigureAwait(false);
        Assert.That((player.Attributes![Stats.BaseEnergy], character.LevelUpPoints), Is.EqualTo((1000f + added, free - added)));
        Assert.That(views.TakeLog(), Does.Contain($"{Stats.BaseEnergy.Designation} +{added}"));
        await new IncreaseStatsAction().IncreaseStatsAsync(player, Stats.BaseLeadership).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"{Stats.BaseLeadership.Designation} +0" }));
        new SaveKeyConfigurationAction().SaveKeyConfiguration(player, [1, 2]);
        Assert.That(character.KeyConfiguration, Is.EqualTo(new byte[] { 1, 2 }));
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        views.TakeLog();
        await new IncreaseStatsAction().IncreaseStatsAsync(player, Stats.BaseEnergy).ConfigureAwait(false);
        new SaveKeyConfigurationAction().SaveKeyConfiguration(player, [3]);
        Assert.That((views.TakeLog().Length, character.KeyConfiguration!.Length), Is.EqualTo((0, 2)));
    }
}
