// <copyright file="ServerCoverage181To195Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HNMO.Security.Core;

/// <summary>Behavioral tests for server coverage audit rows 181-195 (<c>HNMO.Tests</c>).</summary>
[TestFixture]
public class ServerCoverage181To195Tests
{
    private static readonly MethodInfo OpenAndMethod = typeof(PackageCheck)
        .GetMethod("OpenAnd", BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>Row 185: <see cref="LicenceHeartbeatVerifier.VerifyWithKeys"/> handles empty/zero-length key lists and short-circuits on non-signature errors.</summary>
    [Test]
    public void Row185_LicenceHeartbeatVerifier_VerifyWithKeys_HandlesEmptyKeysAndShortCircuitsNonSignatureErrors()
    {
        var emptyKeysResult = LicenceHeartbeatVerifier.VerifyWithKeys(
            Encoding.UTF8.GetBytes("{}"),
            Array.Empty<byte[]>(),
            "lic-1",
            "mach-1",
            "boot-1");
        Assert.That(emptyKeysResult.IsValid, Is.False);
        Assert.That(emptyKeysResult.Status, Is.EqualTo(LicenceHeartbeatStatus.InvalidSignature));

        var zeroOnlyResult = LicenceHeartbeatVerifier.VerifyWithKeys(
            Encoding.UTF8.GetBytes("{}"),
            new[] { Array.Empty<byte>() },
            "lic-1",
            "mach-1",
            "boot-1");
        Assert.That(zeroOnlyResult.IsValid, Is.False);
        Assert.That(zeroOnlyResult.Status, Is.EqualTo(LicenceHeartbeatStatus.InvalidSignature));

        var malformedResult = LicenceHeartbeatVerifier.VerifyWithKeys(
            Encoding.UTF8.GetBytes("not-json"),
            new[] { Array.Empty<byte>(), new byte[] { 1, 2, 3 } },
            "lic-1",
            "mach-1",
            "boot-1");
        Assert.That(malformedResult.IsValid, Is.False);
        Assert.That(malformedResult.Status, Is.EqualTo(LicenceHeartbeatStatus.Malformed));
    }

    /// <summary>Row 186: <see cref="PackageCheck"/> <c>OpenAnd</c> returns null for missing files, reads bytes when present, and retries transient sharing violations.</summary>
    [Test]
    public async Task Row186_PackageCheck_OpenAnd_ReadsFileAndRetriesTransientLock()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-openand-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            Func<FileStream, byte[]> readAll = static s =>
            {
                var buf = new byte[s.Length];
                s.ReadExactly(buf);
                return buf;
            };

            var missingPath = Path.Combine(tempDir, "missing.bin");
            Assert.That(OpenAndMethod.Invoke(null, [missingPath, readAll]), Is.Null);

            var dataPath = Path.Combine(tempDir, "data.bin");
            var expected = new byte[] { 10, 20, 30, 40 };
            File.WriteAllBytes(dataPath, expected);

            // Hold an exclusive lock briefly, then release so OpenAnd's retry loop succeeds.
            var holder = new FileStream(dataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var releaseTask = Task.Run(async () =>
            {
                await Task.Delay(120).ConfigureAwait(false);
                holder.Dispose();
            });

            var actual = (byte[]?)OpenAndMethod.Invoke(null, [dataPath, readAll]);
            await releaseTask.ConfigureAwait(false);
            Assert.That(actual, Is.EqualTo(expected));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
