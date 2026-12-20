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
            ],
        };

        var candidates = entry.BuildCandidateBaseUrls();
        Assert.That(candidates, Is.EqualTo(new[]
        {
            "https://primary.example",
            "https://standby-a.example",
            "http://standby-b.example:8080",
        }));
    }
}
