// <copyright file="DirectionExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.DataModel.Configuration;

/// <summary>Tests the directions of the client.</summary>
[TestFixture]
internal class DirectionExtensionsTests
{
    /// <summary>The client counts from 0, and it knows no missing direction.</summary>
    [Test]
    public void Directions()
    {
        for (byte i = 0; i < 8; i++)
        {
            Assert.That(((int)i.ParseAsDirection(), i.ParseAsDirection().ToPacketByte()), Is.EqualTo((i + 1, i)));
        }

        Assert.That(Direction.Undefined.ToPacketByte(), Is.Zero);
    }
}
