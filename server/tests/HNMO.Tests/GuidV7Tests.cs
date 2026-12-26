// <copyright file="GuidV7Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Persistence;

/// <summary>
/// Tests for the <see cref="GuidV7"/>.
/// </summary>
[TestFixture]
public class GuidV7Tests
{
    /// <summary>
    /// The id starts with the time, the most significant byte first, and names its version and variant.
    /// </summary>
    [Test]
    public void LayoutIsVersionSeven()
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds(0x0123456789AB);

        var bytes = GuidV7.NewGuid(time).ToByteArray(bigEndian: true);

        Assert.That(bytes[..6], Is.EqualTo(new byte[] { 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB }));
        Assert.That(bytes[6] >> 4, Is.EqualTo(7));
        Assert.That(bytes[8] >> 6, Is.EqualTo(0b10));
    }

    /// <summary>
    /// A later id sorts behind an earlier one, as the database compares them. That keeps new rows at the end of an index.
    /// </summary>
    [Test]
    public void LaterIdsSortBehindEarlierOnes()
    {
        var start = new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
        var ids = Enumerable.Range(0, 1000).Select(i => GuidV7.NewGuid(start.AddMilliseconds(i * 97))).ToList();

        Assert.That(ids.Select(id => id.ToString("N")), Is.Ordered.Using((IComparer<string>)StringComparer.Ordinal));
        Assert.That(ids, Is.Unique);
    }
}
