// <copyright file="AddSummonedMonstersToScopeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Packets.Tests.ServerToClient;

using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Regression tests for <see cref="AddSummonedMonstersToScopeRef"/> custom monster indexing.
/// </summary>
[TestFixture]
public class AddSummonedMonstersToScopeTests
{
    /// <summary>
    /// Verifies that the custom indexer advances past the 10-byte <c>OwnerCharacterName</c> (bytes 9..18),
    /// reads <c>EffectCount</c> at offset 19, preserves active effects starting at offset 20, and computes
    /// the exact <see cref="AddSummonedMonstersToScopeRef.FinalSize"/>.
    /// </summary>
    [Test]
    public void CustomIndexerUsesTwentyByteHeaderAndPreservesOwnerNameAndEffects()
    {
        var firstSize = AddSummonedMonstersToScopeRef.SummonedMonsterDataRef.GetRequiredSize(2);
        var secondSize = AddSummonedMonstersToScopeRef.SummonedMonsterDataRef.GetRequiredSize(0);
        var totalSize = AddSummonedMonstersToScopeRef.GetRequiredSize(1, firstSize) + secondSize;
        var buffer = new byte[totalSize];

        var packet = new AddSummonedMonstersToScopeRef(buffer)
        {
            MonsterCount = 2,
        };

        // 10-character owner name leaves non-zero ASCII 'X' (0x58) at offset 18 inside entry 0.
        var first = packet[0];
        first.Id = 0x8123;
        first.TypeNumber = 0x001A;
        first.CurrentPositionX = 120;
        first.CurrentPositionY = 121;
        first.TargetPositionX = 122;
        first.TargetPositionY = 123;
        first.Rotation = 3;
        first.OwnerCharacterName = "OwnerNameX";
        first.EffectCount = 2;
        var effect0 = first[0];
        effect0.Id = 0x05;
        var effect1 = first[1];
        effect1.Id = 0x09;

        var second = packet[1];
        second.Id = 0x0456;
        second.TypeNumber = 0x002B;
        second.CurrentPositionX = 130;
        second.CurrentPositionY = 131;
        second.TargetPositionX = 132;
        second.TargetPositionY = 133;
        second.Rotation = 5;
        second.OwnerCharacterName = "SecondOne";
        second.EffectCount = 0;

        Assert.That(buffer[5 + 18], Is.EqualTo((byte)'X'));
        Assert.That(buffer[5 + 19], Is.EqualTo(2));
        Assert.That(buffer[5 + 20], Is.EqualTo(0x05));
        Assert.That(buffer[5 + 21], Is.EqualTo(0x09));

        Assert.That(packet[0].OwnerCharacterName, Is.EqualTo("OwnerNameX"));
        Assert.That(packet[0].EffectCount, Is.EqualTo(2));
        Assert.That(packet[0][0].Id, Is.EqualTo(0x05));
        Assert.That(packet[0][1].Id, Is.EqualTo(0x09));

        Assert.That(packet[1].Id, Is.EqualTo(0x0456));
        Assert.That(packet[1].TypeNumber, Is.EqualTo(0x002B));
        Assert.That(packet[1].OwnerCharacterName, Is.EqualTo("SecondOne"));
        Assert.That(packet[1].EffectCount, Is.EqualTo(0));
        Assert.That(packet.FinalSize, Is.EqualTo(totalSize));
    }
}
