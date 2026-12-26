// <copyright file="RestoreCopiesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Unit tests for copy names, 63-byte limits, recovery choice rules, and initial notice state.</summary>
[TestFixture]
public class RestoreCopiesTests
{
    private static readonly Guid RestoreId = Guid.Parse("0123456789abcdef0123456789abcdef");

    /// <summary>Copy names keep a deterministic 63-byte maximum even for a 63-byte target name.</summary>
    [Test]
    public void ValidTargetNamesFitWithin63Bytes()
    {
        var maxAscii = new string('a', 63);
        var maxUtf8 = new string('\u20AC', 21); // 21 * 3 = 63 UTF-8 bytes
        Assert.That(RestoreCopies.MaximumNameBytes, Is.EqualTo(63));
        foreach (var target in new[] { "hnmo", "hnmo_s9", maxAscii, maxUtf8 })
        {
            Assert.That(RestoreCopies.IsValidTargetName(target), Is.True, target);
            var filled = RestoreCopies.GetFilledName(target, RestoreId);
            var old = RestoreCopies.GetOldName(target, RestoreId);
            Assert.That(Encoding.UTF8.GetByteCount(filled), Is.LessThanOrEqualTo(63));
            Assert.That(Encoding.UTF8.GetByteCount(old), Is.EqualTo(Encoding.UTF8.GetByteCount(filled)));
            Assert.That(filled, Does.Contain("_rst_" + RestoreId.ToString("N")));
            Assert.That(old, Does.Contain("_old_" + RestoreId.ToString("N")));
        }

        Assert.That(Encoding.UTF8.GetByteCount(RestoreCopies.GetFilledName(maxAscii, RestoreId)), Is.EqualTo(63));
    }

    /// <summary>The prefix separates names that sanitize identically and replaces empty sanitized prefixes with <c>db</c>.</summary>
    [Test]
    public void PrefixesStayDistinctAndSafe()
    {
        var hyphen = RestoreCopies.GetPrefix("a-b");
        var dot = RestoreCopies.GetPrefix("a.b");
        Assert.That(hyphen, Is.Not.EqualTo(dot));
        Assert.That(hyphen, Does.StartWith("a_b_"));

        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("---")))[..8];
        Assert.That(RestoreCopies.GetPrefix("---"), Is.EqualTo("____" + expectedHash));
    }

    /// <summary>The maintenance database and names exceeding 63 UTF-8 bytes are refused.</summary>
    /// <param name="target">The invalid target name.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("postgres")]
    public void RefusesInvalidTargets(string? target)
    {
        Assert.That(RestoreCopies.IsValidTargetName(target), Is.False);
        Assert.Throws<ArgumentException>(() => RestoreCopies.GetFilledName(target!, RestoreId));
        Assert.Throws<ArgumentException>(() => RestoreCopies.GetOldName(target!, RestoreId));
    }

    /// <summary>Targets longer than 63 bytes in ASCII or multi-byte UTF-8 are refused.</summary>
    [Test]
    public void RefusesTargetsExceeding63Bytes()
    {
        foreach (var oversized in new[] { new string('a', 64), new string('\u20AC', 22) })
        {
            Assert.That(Encoding.UTF8.GetByteCount(oversized), Is.GreaterThan(63));
            Assert.That(RestoreCopies.IsValidTargetName(oversized), Is.False);
            Assert.Throws<ArgumentException>(() => RestoreCopies.GetFilledName(oversized, RestoreId));
            Assert.Throws<ArgumentException>(() => RestoreCopies.GetOldName(oversized, RestoreId));
        }
    }

    /// <summary>Recovery prefers an <c>_old_</c> copy that has an <c>_rst_</c> partner, and otherwise the newest <c>_old_</c>.</summary>
    [Test]
    public void ChooseAndPartnerRules()
    {
        var olderPartneredId = Guid.Parse("11111111111111111111111111111111");
        var newerOrphanId = Guid.Parse("22222222222222222222222222222222");
        var otherId = Guid.Parse("33333333333333333333333333333333");

        var olderOld = new RestoreCopies.Entry(RestoreCopies.GetOldName("hnmo", olderPartneredId), 100, false, null, false);
        var olderFilled = new RestoreCopies.Entry(RestoreCopies.GetFilledName("hnmo", olderPartneredId), 101, true, null, false);
        var newerOld = new RestoreCopies.Entry(RestoreCopies.GetOldName("hnmo", newerOrphanId), 200, false, null, false);
        var anotherOld = new RestoreCopies.Entry(RestoreCopies.GetOldName("hnmo", otherId), 150, false, RestoreCopies.KeepComment, false);

        List<RestoreCopies.Entry> mixed = [olderOld, olderFilled, newerOld, anotherOld];
        Assert.That(RestoreCopies.HasPartner("hnmo", olderOld, mixed), Is.True);
        Assert.That(RestoreCopies.HasPartner("hnmo", olderFilled, mixed), Is.True);
        Assert.That(RestoreCopies.HasPartner("hnmo", newerOld, mixed), Is.False);
        Assert.That(RestoreCopies.Choose("hnmo", mixed), Is.EqualTo(olderOld));

        List<RestoreCopies.Entry> unpartnered = [olderOld, newerOld, anotherOld];
        Assert.That(RestoreCopies.Choose("hnmo", unpartnered), Is.EqualTo(newerOld));
    }

    /// <summary>A newly constructed provider starts with no interrupted-restore notices.</summary>
    [Test]
    public void ProviderNoticesStartEmpty()
    {
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance);
        Assert.That(provider.Notices, Is.Empty);
    }
}
