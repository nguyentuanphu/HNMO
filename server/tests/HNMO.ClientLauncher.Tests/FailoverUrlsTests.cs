// <copyright file="FailoverUrlsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using HNMO.ClientLauncher;
using NUnit.Framework;

/// <summary>
/// Unit tests verifying launcher failover URL candidate ordering and deduplication.
/// </summary>
[TestFixture]
public sealed class FailoverUrlsTests
{
    /// <summary>Verifies <see cref="SavedServerEntry.BuildCandidateBaseUrls"/> returns primary first, deduplicates, and filters invalid schemes.</summary>
    [Test]
    public void BuildCandidateBaseUrls_OrdersPrimaryThenDeduplicatedValidFailovers()
    {
        var entry = new SavedServerEntry
        {
            WebsiteUrl = "https://primary.example/",
            FailoverUrls =
            [
                "https://PRIMARY.EXAMPLE",
                "https://standby-a.example/",
                "ftp://bad.example",
                " ",
                "http://standby-b.example:8080",
                "https://standby-a.example",
                "https://standby-c.example:8443/",
            ],
        };

        var candidates = entry.BuildCandidateBaseUrls();
        Assert.That(candidates, Is.EqualTo(new[]
        {
            "https://primary.example",
            "https://standby-a.example",
            "https://standby-c.example:8443",
        }));
    }

    /// <summary>Verifies unsafe failover URLs are rejected and loopback HTTP requires explicit opt-in.</summary>
    [Test]
    public void BuildCandidateBaseUrls_RejectsUnsafeUrlsAndGatesLoopbackHttp()
    {
        var entry = new SavedServerEntry
        {
            WebsiteUrl = "https://primary.example",
            FailoverUrls =
            [
                "https://user:pass@standby.example",
                "https://standby.example/admin",
                "https://standby.example?token=1",
                "https://standby.example#frag",
                "https://10.0.0.1",
                "https://172.16.0.10",
                "https://192.168.1.5",
                "https://169.254.169.254",
                "https://[::ffff:169.254.169.254]",
                "https://[fc00::1]",
                "https://metadata.google.internal",
                "https://metadata.google.internal.",
                "http://sub.localhost:8080",
                "https://2130706433",
                "https://0x7f000001",
                "https://127.1",
                "https://0177.0.0.1",
                "https://0.0.0.0",
                "https://localhost.",
                "http://127.0.0.1:8080",
                "http://localhost:8080",
            ],
        };

        Assert.That(entry.BuildCandidateBaseUrls(), Is.EqualTo(new[] { "https://primary.example" }));
        Assert.That(entry.BuildCandidateBaseUrls(allowLoopbackHttp: true), Is.EqualTo(new[]
        {
            "https://primary.example",
            "https://localhost.",
            "http://127.0.0.1:8080",
            "http://localhost:8080",
        }));
    }
}
