// <copyright file="SkillRequirementValuesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Buffers.Binary;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer.RemoteView.Character;

/// <summary>
/// The games are told what the skills ask, as the server checks it.
/// </summary>
[TestFixture]
internal class SkillRequirementValuesTest
{
    private const short EvilSpirit = 9;

    /// <summary>
    /// Evil Spirit asks for energy only, no level; what a host changes is sent.
    /// </summary>
    [Test]
    public async Task TheValuesAreTheOnesTheServerChecksAsync()
    {
        var (_, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var wizard = configuration.CharacterClasses.First(c => c.Number == 0);
        var evilSpirit = SkillRequirementValues.Of(configuration.Skills, wizard).Single(s => s.Number == EvilSpirit);
        Assert.That(evilSpirit, Is.EqualTo(new SkillRequirementValues(EvilSpirit, 0, 0, 0, 220, 0)));

        var definition = configuration.Skills.First(s => s.Number == EvilSpirit);
        definition.Requirements.First(r => r.Attribute == Stats.TotalEnergy).MinimumValue = 70_000;
        Assert.That(SkillRequirementValues.Of(configuration.Skills, wizard).Single(s => s.Number == EvilSpirit).Energy, Is.EqualTo(70_000));
    }

    /// <summary>
    /// The message holds 20 bytes per skill in the order both games read.
    /// </summary>
    [Test]
    public void TheMessageHasTheOrderBothGamesRead()
    {
        var packet = HnmoSkillRequirementsViewPlugIn.Serialize([new(1, 2, 3, 4, 5, 6), new(337, 0, 0, 0, 70_000, 0)]);
        Assert.That(packet, Has.Length.EqualTo(45));
        Assert.That(packet[..9], Is.EqualTo(new byte[] { 0xC2, 0, 45, 0xF5, 0x7A, 1, 0, 2, 0 }));
        Assert.That(Enumerable.Range(0, 4).Select(i => BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(9 + (i * 4)))), Is.EqualTo(new[] { 3, 4, 5, 6 }));
        Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(25)), Is.EqualTo(337));
        Assert.That(BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(37)), Is.EqualTo(70_000));
    }
}
