// <copyright file="GuidV7Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

/// <summary>Tests <see cref="GuidV7"/> with the vectors GV7-01 to GV7-03. The random part can't be given, so it is covered.</summary>
[TestFixture]
public class GuidV7Tests
{
    /// <summary>GV7-01: The time is written with its lowest byte first and without its lowest 16 bits.</summary>
    /// <param name="milliseconds">The time.</param>
    /// <param name="expectedStart">The start of the text of the identifier.</param>
    [TestCase(1766304000123, "ec3f9b01-0000-7", Description = "GV7-01")]
    [TestCase(0, "00000000-0000-7", Description = "GV7-03")]
    [TestCase(65535, "00000000-0000-7", Description = "The lowest 16 bits are lost.")]
    [TestCase(65536, "01000000-0000-7")]
    [TestCase(-1, "ffffffff-ffff-7", Description = "Before 1970.")]
    public void TimeIsAtTheStart(long milliseconds, string expectedStart)
    {
        Assert.That(GuidV7.NewGuid(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)).ToString(), Does.StartWith(expectedStart));
    }

    /// <summary>GV7-02.</summary>
    [Test]
    public void EachIdentifierIsNew()
    {
        var identifiers = Enumerable.Range(0, 1000).Select(_ => GuidV7.NewGuid()).ToList();
        Assert.That(identifiers, Is.Unique.And.None.EqualTo(Guid.Empty));
        Assert.That(identifiers.Select(x => x.Version), Is.All.EqualTo(7));
    }

    /// <summary>The time is the current one.</summary>
    [Test]
    public void CurrentTimeIsUsed()
    {
        var before = GetTime(GuidV7.NewGuid(DateTimeOffset.UtcNow));
        var actual = GetTime(GuidV7.NewGuid());
        Assert.That(actual, Is.InRange(before, GetTime(GuidV7.NewGuid(DateTimeOffset.UtcNow))));
    }

    /// <summary>All bits behind the time are random, except the four of the version. The variant isn't set.</summary>
    [Test]
    public void OtherBitsAreRandom()
    {
        var seen = new byte[16];
        var missing = new byte[16];
        for (var i = 0; i < 1000; i++)
        {
            var bytes = GuidV7.NewGuid(DateTimeOffset.UnixEpoch).ToByteArray(bigEndian: true);
            for (var j = 0; j < 16; j++)
            {
                seen[j] |= bytes[j];
                missing[j] |= (byte)~bytes[j];
            }
        }

        Assert.That(seen, Is.EqualTo(Convert.FromHexString("0000000000007FFFFFFFFFFFFFFFFFFF")));
        Assert.That(missing, Is.EqualTo(Convert.FromHexString("FFFFFFFFFFFF8FFFFFFFFFFFFFFFFFFF")));
    }

    private static long GetTime(Guid guid)
    {
        var bytes = guid.ToByteArray(bigEndian: true);
        return bytes.Take(6).Select((value, index) => (long)value << (8 * index)).Sum();
    }
}
