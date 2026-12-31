// <copyright file="DevQaBotStudioLeaseFileTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.GameLogic.DevQa;
using HNMO.Security.Core;
using HNMO.Web.Api;

/// <summary>Tests how <see cref="DevQaBotStudioHostService"/> reads the lease file which the hub gives.</summary>
[TestFixture]
public sealed class DevQaBotStudioLeaseFileTest
{
    /// <summary>
    /// The hub writes the first 16 digits of the SHA-256 of its public key as <c>kid</c>. Such a lease has to come as far
    /// as the check of its signature. (Only the hub can sign a valid one.)
    /// </summary>
    [Test]
    public void KnowsTheKeyByTheNameTheHubGivesIt()
    {
        var der = PemEncodingToDer(SecurityKeys.Documents[0]);
        var kid = Convert.ToHexString(SHA256.HashData(der))[..16].ToLowerInvariant();
        Assert.That(GetErrorCode($$$"""{"schemaVersion":1,"domain":"HNMO-DEV-QA-LEASE-V1","kid":"{{{kid}}}","signatureBase64Url":"{{{new string('A', 86)}}}","payload":{}}"""), Does.StartWith("DQB_SIGNATURE"));
        Assert.That(GetErrorCode($$$"""{"schemaVersion":1,"domain":"HNMO-DEV-QA-LEASE-V1","kid":"0123456789abcdef","signatureBase64Url":"{{{new string('A', 86)}}}","payload":{}}"""), Is.EqualTo("DQB_UNTRUSTED_KID"));
    }

    /// <summary>The status page answers also with a broken file.</summary>
    /// <param name="content">The content of the file.</param>
    [TestCase("")]
    [TestCase("{")]
    [TestCase("[]")]
    [TestCase("""{"schemaVersion":null,"domain":"HNMO-DEV-QA-LEASE-V1","kid":"x","signatureBase64Url":"x","payload":{}}""")]
    [TestCase("""{"schemaVersion":1,"domain":5,"kid":"x","signatureBase64Url":"x","payload":{}}""")]
    [TestCase("""{"schemaVersion":1,"domain":"\ud800","kid":"x","signatureBase64Url":"x","payload":{}}""")]
    public void AnswersWithABrokenFile(string content) => Assert.That(GetErrorCode(content), Does.StartWith("DQB_"));

    private static string? GetErrorCode(string content)
    {
        var directory = Directory.CreateTempSubdirectory("hnmo-lease").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, DevQaBotStudioEndpoints.DefaultLeaseFileName), content);
            return new DevQaBotStudioHostService(new DevQaSwarmGuard(isIsolatedTestMode: false), () => true, directory).GetStatus().ErrorCode;
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static byte[] PemEncodingToDer(byte[] pem)
        => Convert.FromBase64String(string.Concat(System.Text.Encoding.ASCII.GetString(pem).Split('\n').Where(l => !l.Contains("---", StringComparison.Ordinal))).Trim());
}
