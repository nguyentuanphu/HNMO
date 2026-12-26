// <copyright file="SharedCoinGidTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using HNMO.Interfaces;

/// <summary>Tests <see cref="SharedCoinRealm"/> and <see cref="SharedCoinGid"/> against vectors RLM-03 and COIN-01.</summary>
[TestFixture]
[NonParallelizable]
public sealed class SharedCoinGidTests
{
    private static readonly Guid SampleOperationId = Guid.Parse("01950000-1111-7222-8333-444455556666");

    /// <summary>RLM-03: realm identifier resolution precedence, sanitization, fallback, and 48-char truncation.</summary>
    /// <param name="explicitId">The explicit realm identifier argument.</param>
    /// <param name="envVar">The simulated <c>HNMO_REALM_ID</c> environment variable value.</param>
    /// <param name="seasonKey">The fallback season key.</param>
    /// <param name="expected">The expected resolved realm identifier.</param>
    [TestCase("S9-World_2", "ignored", "s9", "s9-world_2")]
    [TestCase(null, "Arena#1!Prod", "arena", "arena-1-prod")]
    [TestCase(null, "abcdefghijklmnopqrstuvwxyz01234567890123456789EXTRA", "s9", "abcdefghijklmnopqrstuvwxyz01234567890123456789ex")]
    [TestCase("   ", null, "classic", "classic")]
    [TestCase(null, "!!!", null, "s6")]
    public void RealmResolveMatchesRlm03(string? explicitId, string? envVar, string? seasonKey, string expected)
    {
        var resolved = SharedCoinRealm.Resolve(
            explicitId,
            key => key == SharedCoinRealm.EnvironmentVariableName ? envVar : null,
            seasonKey);

        Assert.That(resolved, Is.EqualTo(expected));
        Assert.That(resolved.Length, Is.LessThanOrEqualTo(48));
    }

    /// <summary>Verifies single-argument <see cref="SharedCoinRealm.Resolve(string?)"/> reads <c>HNMO_REALM_ID</c> and trims whitespace.</summary>
    [Test]
    public void RealmResolveUsesEnvironmentVariableWhenExplicitIsBlank()
    {
        var previous = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "  S9-Test#2  ");
            Assert.That(SharedCoinRealm.Resolve("   "), Is.EqualTo("s9-test-2"));

            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, null);
            Assert.That(SharedCoinRealm.Resolve(), Is.EqualTo(HnmoSeasonInstance.Current));
        }
        finally
        {
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, previous);
        }
    }

    /// <summary>COIN-01: recovery advisory lock keys match little-endian SHA-256 vectors.</summary>
    /// <param name="realm">The resolved realm identifier.</param>
    /// <param name="expectedKey">The expected signed 64-bit advisory lock key.</param>
    [TestCase("s6", -8491620435578573017L)]
    [TestCase("s9", 6813321584129391616L)]
    [TestCase("arena", 3147872859558368974L)]
    [TestCase("classic", 5752009408607362856L)]
    [TestCase("s9-world-2", -2025827490995336677L)]
    public void RecoveryLockKeysMatchCoin01(string realm, long expectedKey)
        => Assert.That(SharedCoinGid.RecoveryLockKey(realm), Is.EqualTo(expectedKey));

    /// <summary>COIN-01: GID formatting, LIKE patterns, parsing, and operation advisory lock keys match vectors.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="expectedGid">The expected GID.</param>
    /// <param name="expectedLike">The expected SQL LIKE pattern.</param>
    /// <param name="expectedLockKey">The expected operation lock key.</param>
    [TestCase("s9", "hnmo:s9:01950000111172228333444455556666", "hnmo:s9:%", -8303889625547322416L)]
    [TestCase("arena", "hnmo:arena:01950000111172228333444455556666", "hnmo:arena:%", 4716536560169926925L)]
    [TestCase("classic", "hnmo:classic:01950000111172228333444455556666", "hnmo:classic:%", -8192190939905061496L)]
    public void GidFormatAndOperationLockKeysMatchCoin01(string realm, string expectedGid, string expectedLike, long expectedLockKey)
    {
        var gid = SharedCoinGid.Create(SampleOperationId, realm);
        Assert.Multiple(() =>
        {
            Assert.That(gid, Is.EqualTo(expectedGid));
            Assert.That(SharedCoinGid.IsValid(gid), Is.True);
            Assert.That(SharedCoinGid.TryParse(gid, out var parsedRealm, out var parsedId), Is.True);
            Assert.That(parsedRealm, Is.EqualTo(realm));
            Assert.That(parsedId, Is.EqualTo(SampleOperationId));
            Assert.That(SharedCoinGid.LikePatternForRealm(realm), Is.EqualTo(expectedLike));
            Assert.That(SharedCoinGid.OperationLockKey(gid), Is.EqualTo(expectedLockKey));
        });
    }

    /// <summary>COIN-01: SQL LIKE pattern escapes underscores cleanly with <c>!</c>.</summary>
    [Test]
    public void LikePatternEscapesWildcardsWithBang()
    {
        Assert.That(SharedCoinGid.LikePatternForRealm("s9_world_2"), Is.EqualTo("hnmo:s9!_world!_2:%"));
    }

    /// <summary>COIN-01: invalid GID strings are rejected cleanly.</summary>
    /// <param name="invalidGid">An invalid GID candidate.</param>
    [TestCase("")]
    [TestCase("hnmo:s9;DROP TABLE")]
    [TestCase("hnmo:S9:01950000111172228333444455556666")]
    [TestCase("hnmo:s9:01950000-1111-7222-8333-444455556666")]
    [TestCase("other:s9:01950000111172228333444455556666")]
    [TestCase(null)]
    public void InvalidGidsAreRejected(string? invalidGid)
    {
        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinGid.IsValid(invalidGid), Is.False);
            Assert.That(SharedCoinGid.TryParse(invalidGid, out _, out _), Is.False);
        });
    }
}
