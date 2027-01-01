// <copyright file="PacketStringTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Tests how texts are written into the fields of packets.
/// </summary>
[TestFixture]
public class PacketStringTest
{
    /// <summary>A text which is too long is cut between two characters.</summary>
    /// <param name="text">The text.</param>
    /// <param name="size">The size of the field in bytes.</param>
    /// <param name="expected">What stands in the field.</param>
    [TestCase("HNMO", 10, "HNMO")]
    [TestCase("HNMO", 4, "HNMO")]
    [TestCase("HNMO", 3, "HNM")]
    [TestCase("Bán đồ", 10, "Bán đồ")]
    [TestCase("Bán đồ", 9, "Bán đ")]
    [TestCase("ab\U0001F600", 5, "ab")]
    [TestCase("ab", 0, "")]
    public void ATextWhichIsTooLongIsCut(string text, int size, string expected)
    {
        var field = new byte[size];
        field.AsSpan().WriteString(text, Encoding.UTF8);
        Assert.That(field.AsSpan().ExtractString(0, size, Encoding.UTF8), Is.EqualTo(expected));
    }

    /// <summary>
    /// The name of a store which the client cut in the middle of a letter, because 36 bytes are the limit, can be sent to the
    /// other players.
    /// </summary>
    [Test]
    public void TheNameOfAStoreWhichWasCutInALetterCanBeSent()
    {
        var received = Encoding.UTF8.GetBytes("Tiệm đồ thần cổ giá rẻ ạ").AsSpan(0, 36).ToArray();
        var name = received.AsSpan().ExtractString(0, 36, Encoding.UTF8);
        Assert.That(Encoding.UTF8.GetByteCount(name), Is.GreaterThan(36), "test setup");

        var shops = new PlayerShops(new byte[PlayerShops.GetRequiredSize(1)]) { ShopCount = 1 };
        var shop = shops[0];
        shop.StoreName = name;

        Assert.That(shops[0].StoreName, Does.StartWith("Tiệm đồ thần cổ giá rẻ"));
    }
}
