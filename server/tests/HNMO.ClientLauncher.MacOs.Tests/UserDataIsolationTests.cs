// <copyright file="UserDataIsolationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying i426 test isolation for <see cref="HostProfileLoader"/>,
/// <see cref="ServerCatalog"/>, and <see cref="PakRepairAndUpdater"/>.
/// </summary>
[TestFixture]
public sealed class UserDataIsolationTests
{
    /// <summary>
    /// Verifies that <see cref="HostProfileLoader.GetUserDataDirectory"/>,
    /// <see cref="ServerCatalog.GetCatalogFilePath"/>, <see cref="ServerCatalog.Save"/>,
    /// and <see cref="PakRepairAndUpdater"/> write only inside the isolated test directory
    /// and leave <see cref="HostProfileLoader.GetRealUserDataDirectory"/>'s <c>servers.json</c>
    /// and <c>.hnmo-pak-hash-cache.json</c> untouched.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Test]
    public async Task UserDataHelpers_WriteOnlyInsideIsolatedDirectory_AndLeaveRealPathsUntouchedAsync()
    {
        var realUserDir = HostProfileLoader.GetRealUserDataDirectory();
        var realServersPath = Path.Combine(realUserDir, "servers.json");
        var realPakCachePath = Path.Combine(realUserDir, ".hnmo-pak-hash-cache.json");

        var realServersBefore = CaptureSnapshot(realServersPath);
        var realPakCacheBefore = CaptureSnapshot(realPakCachePath);

        var isolatedRoot = Path.GetFullPath(TestUserDataIsolationFixture.ActiveIsolatedDirectory);
        var resolvedUserDir = Path.GetFullPath(HostProfileLoader.GetUserDataDirectory());
        var resolvedCatalogPath = Path.GetFullPath(ServerCatalog.GetCatalogFilePath());
        var expectedPakCachePath = Path.Combine(resolvedUserDir, ".hnmo-pak-hash-cache.json");

        Assert.Multiple(() =>
        {
            Assert.That(resolvedUserDir, Is.EqualTo(isolatedRoot));
            Assert.That(
                string.Equals(resolvedUserDir, Path.GetFullPath(realUserDir), StringComparison.OrdinalIgnoreCase),
                Is.False,
                "Isolated user-data directory must never equal the real OS user-data directory.");
            Assert.That(resolvedCatalogPath, Is.EqualTo(Path.Combine(isolatedRoot, "servers.json")));
        });

        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-mac-iso-client-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));

        try
        {
            ServerCatalog.Save(new[]
            {
                new SavedServerEntry
                {
                    ServerId = "srv-mac-iso",
                    Name = "Mac Isolated Test Server",
                    Host = "mac-iso.test.invalid",
                    Port = 44406,
                    WebsiteUrl = "https://mac-iso.test.invalid",
                },
            });

            Assert.That(File.Exists(resolvedCatalogPath), Is.True);
            var reloaded = ServerCatalog.Load();
            Assert.That(reloaded.Count, Is.EqualTo(1));
            Assert.That(reloaded[0].Name, Is.EqualTo("Mac Isolated Test Server"));

            var pakBytes = Encoding.UTF8.GetBytes("ISOLATED-PAK-PAYLOAD");
            var pakSha = Convert.ToHexString(SHA256.HashData(pakBytes)).ToLowerInvariant();
            var pakPath = Path.Combine(clientDir, "Data", "hnmo.pak");
            await File.WriteAllBytesAsync(pakPath, pakBytes).ConfigureAwait(false);

            var pakManifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                sha256 = pakSha,
                size = pakBytes.Length,
            }));
            await File.WriteAllBytesAsync(Path.Combine(clientDir, "Data", "hnmo.pak.manifest.json"), pakManifestBytes)
                .ConfigureAwait(false);

            var verifyResult = await PakRepairAndUpdater.VerifyLocalFilesAsync(
                    clientDir,
                    forceFullHash: false,
                    requireManifestSignature: false)
                .ConfigureAwait(false);
            Assert.That(verifyResult.IsValid, Is.True);
            Assert.That(File.Exists(expectedPakCachePath), Is.True);

            var clientManifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                version = "1.0.8",
                generationId = "g-iso",
                files = new[]
                {
                    new
                    {
                        relativePath = "Data/hnmo.pak",
                        sha256 = pakSha,
                        size = pakBytes.Length,
                        url = "https://cdn.example/Data/hnmo.pak",
                    },
                },
            }));

            var plan = await PakRepairAndUpdater.PlanUpdateAsync(
                    clientDir,
                    clientManifestBytes,
                    requireSignature: false,
                    forceFullHash: false)
                .ConfigureAwait(false);
            Assert.That(plan.FilesToUpdate, Is.Empty);
            Assert.That(File.Exists(expectedPakCachePath), Is.True);
        }
        finally
        {
            if (File.Exists(resolvedCatalogPath))
            {
                File.Delete(resolvedCatalogPath);
            }

            if (File.Exists(expectedPakCachePath))
            {
                File.Delete(expectedPakCachePath);
            }

            if (Directory.Exists(clientDir))
            {
                Directory.Delete(clientDir, recursive: true);
            }
        }

        AssertSnapshotUnchanged(realServersPath, realServersBefore);
        AssertSnapshotUnchanged(realPakCachePath, realPakCacheBefore);
    }

    private static FileSnapshot CaptureSnapshot(string path)
    {
        if (!File.Exists(path))
        {
            return new FileSnapshot(false, null, null);
        }

        return new FileSnapshot(true, File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
    }

    private static void AssertSnapshotUnchanged(string path, FileSnapshot before)
    {
        var existsAfter = File.Exists(path);
        Assert.That(existsAfter, Is.EqualTo(before.Existed), $"Real file '{path}' existence changed.");
        if (before.Existed)
        {
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before.Bytes), $"Real file '{path}' contents changed.");
            Assert.That(File.GetLastWriteTimeUtc(path), Is.EqualTo(before.LastWriteUtc), $"Real file '{path}' timestamp changed.");
        }
    }

    private sealed record FileSnapshot(bool Existed, byte[]? Bytes, DateTime? LastWriteUtc);
}
