// <copyright file="TestUserDataIsolationFixture.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using CoreHostProfileLoader = HNMO.ClientLauncher.Core.HostProfileLoader;

/// <summary>
/// Assembly-wide NUnit fixture that redirects all launcher user-data paths
/// (<c>servers.json</c>, <c>creds.json</c>, <c>trusted-host-keys.json</c>, and hash caches)
/// to an isolated temporary directory so tests never read or modify the machine's real HNMO data.
/// </summary>
[SetUpFixture]
public sealed class TestUserDataIsolationFixture
{
    private static string? _activeIsolatedDirectory;
    private string? _isolatedDir;
    private string? _previousCatalogOverride;
    private string? _previousCoreOverride;
    private string? _previousEnvVar;

    /// <summary>Gets the active isolated temporary user-data directory for the current test run.</summary>
    internal static string ActiveIsolatedDirectory =>
        _activeIsolatedDirectory ?? throw new InvalidOperationException("TestUserDataIsolationFixture has not initialized.");

    /// <summary>Creates the isolated test user-data folder and installs all path overrides.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-client-launcher-tests-" + Guid.NewGuid().ToString("N"));
        this._isolatedDir = Path.Combine(tempRoot, "HNMO");
        Directory.CreateDirectory(this._isolatedDir);

        this._previousCatalogOverride = ServerCatalog.UserDataDirectoryOverrideForTests;
        this._previousCoreOverride = CoreHostProfileLoader.UserDataDirectoryOverrideForTests;
        this._previousEnvVar = Environment.GetEnvironmentVariable(ServerCatalog.TestUserDataDirectoryEnvVar);

        _activeIsolatedDirectory = this._isolatedDir;
        ServerCatalog.UserDataDirectoryOverrideForTests = this._isolatedDir;
        CoreHostProfileLoader.UserDataDirectoryOverrideForTests = this._isolatedDir;
        Environment.SetEnvironmentVariable(ServerCatalog.TestUserDataDirectoryEnvVar, this._isolatedDir);
    }

    /// <summary>Restores original path overrides and removes the temporary test user-data directory.</summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        ServerCatalog.UserDataDirectoryOverrideForTests = this._previousCatalogOverride;
        CoreHostProfileLoader.UserDataDirectoryOverrideForTests = this._previousCoreOverride;
        Environment.SetEnvironmentVariable(ServerCatalog.TestUserDataDirectoryEnvVar, this._previousEnvVar);
        _activeIsolatedDirectory = null;

        var tempRoot = string.IsNullOrWhiteSpace(this._isolatedDir) ? null : Path.GetDirectoryName(this._isolatedDir);
        if (!string.IsNullOrWhiteSpace(tempRoot) && Directory.Exists(tempRoot))
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup on Windows if an external file handle lingers briefly.
            }
        }
    }
}
