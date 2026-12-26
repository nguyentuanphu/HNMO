// <copyright file="TestUserDataIsolationFixture.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System;
using System.IO;
using HNMO.ClientLauncher.Core;
using NUnit.Framework;

/// <summary>
/// Assembly-wide NUnit fixture that redirects <see cref="HostProfileLoader.GetUserDataDirectory"/>
/// (<c>servers.json</c>, <c>.hnmo-pak-hash-cache.json</c>, <c>trusted-host-keys.json</c>, and logs)
/// to an isolated temporary directory so tests never read or modify the machine's real HNMO user data.
/// </summary>
[SetUpFixture]
public sealed class TestUserDataIsolationFixture
{
    private static string? _activeIsolatedDirectory;
    private string? _isolatedDir;
    private string? _previousOverride;
    private string? _previousEnvVar;

    /// <summary>Gets the active isolated temporary user-data directory for the current test run.</summary>
    internal static string ActiveIsolatedDirectory =>
        _activeIsolatedDirectory ?? throw new InvalidOperationException("TestUserDataIsolationFixture has not initialized.");

    /// <summary>Creates the isolated test user-data folder and installs path overrides.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        this._isolatedDir = Path.Combine(Path.GetTempPath(), "hnmo-macos-launcher-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._isolatedDir);

        this._previousOverride = HostProfileLoader.UserDataDirectoryOverrideForTests;
        this._previousEnvVar = Environment.GetEnvironmentVariable(HostProfileLoader.TestUserDataDirectoryEnvVar);

        _activeIsolatedDirectory = this._isolatedDir;
        HostProfileLoader.UserDataDirectoryOverrideForTests = this._isolatedDir;
        Environment.SetEnvironmentVariable(HostProfileLoader.TestUserDataDirectoryEnvVar, this._isolatedDir);
    }

    /// <summary>Restores original path overrides and deletes the temporary test user-data directory.</summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        HostProfileLoader.UserDataDirectoryOverrideForTests = this._previousOverride;
        Environment.SetEnvironmentVariable(HostProfileLoader.TestUserDataDirectoryEnvVar, this._previousEnvVar);
        _activeIsolatedDirectory = null;

        if (!string.IsNullOrWhiteSpace(this._isolatedDir) && Directory.Exists(this._isolatedDir))
        {
            try
            {
                Directory.Delete(this._isolatedDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup if a file handle lingers briefly.
            }
        }
    }
}
