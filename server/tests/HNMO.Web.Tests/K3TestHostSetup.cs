// <copyright file="K3TestHostSetup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// K3: giving items or coins needs the host account. The tests keep their host settings in a temporary file (never the
/// real settings next to the test binaries), and the shared test admin of
/// <see cref="Mcp.AdminOperationTestServices"/> is the host.
/// </summary>
[SetUpFixture]
public sealed class K3TestHostSetup
{
    /// <summary>The login name of the test host account.</summary>
    internal const string HostLogin = "test-admin";

    private static string? _path;

    /// <summary>Gets the path of the shared test host settings.</summary>
    internal static string SharedPath => _path ?? throw new InvalidOperationException("The K3 test host setup did not run.");

    /// <summary>Writes the shared test host settings.</summary>
    [OneTimeSetUp]
    public void SetUp()
    {
        _path = Path.Combine(Directory.CreateTempSubdirectory("hnmo-k3-host-").FullName, "hnmo-settings.json");
        AdminGiftAuthorityService.HostSettingsPathOverride = _path;
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings { HostLoginName = HostLogin, HostAdminUserId = HostId });
        HNMO.GameLogic.Bots.BotLimit.LinkCheck = () => true;
    }

    /// <summary>The id of the test host account (the shared test admin's id).</summary>
    internal const string HostId = "test-admin-id";

    /// <summary>Removes the shared test host settings.</summary>
    [OneTimeTearDown]
    public void TearDown()
    {
        AdminGiftAuthorityService.HostSettingsPathOverride = null;
        HNMO.GameLogic.Bots.BotLimit.LinkCheck = HNMO.GameLogic.Bots.BotLimit.IsHostLinked;
        if (_path is not null && Path.GetDirectoryName(_path) is { } dir && Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Makes <paramref name="loginName"/> the host in the shared test settings.</summary>
    /// <param name="loginName">The host login name.</param>
    /// <param name="id">The host's stable id (an admin user id, or in MCP tests the API key's id); the host is bound to it.</param>
    internal static void UseHost(string loginName, string? id = null)
    {
        AdminGiftAuthorityService.HostSettingsPathOverride = SharedPath;
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = loginName,
            HostAdminUserId = id ?? (string.Equals(loginName, HostLogin, StringComparison.Ordinal) ? HostId : string.Empty),
        });
    }
}
