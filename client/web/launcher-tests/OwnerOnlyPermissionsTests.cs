// <copyright file="OwnerOnlyPermissionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;

/// <summary>
/// Tests for owner + SYSTEM (Windows) and <c>0600</c>/<c>0700</c> (Unix) file permission hardening (i262 Slice 1).
/// </summary>
[TestFixture]
public sealed class OwnerOnlyPermissionsTests
{
    /// <summary>Verifies Unix owner-only mode constants are strictly <c>0600</c> and <c>0700</c>.</summary>
    [Test]
    public void UnixModeConstants_AreStrictlyOwnerOnly()
    {
        Assert.That((int)OwnerOnlyFilePermissions.OwnerOnlyFileMode, Is.EqualTo(Convert.ToInt32("600", 8)));
        Assert.That((int)OwnerOnlyFilePermissions.OwnerOnlyDirectoryMode, Is.EqualTo(Convert.ToInt32("700", 8)));
    }

    /// <summary>Verifies <see cref="OwnerOnlyPermissions.RestrictFile"/> and <see cref="WebsiteKeyFile.TryWriteAtomic"/> protect files cleanly.</summary>
    [Test]
    public void WebsiteKeyFileAndOwnerOnlyPermissions_RestrictAclOrMode()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-acl-");
        try
        {
            var tokenPath = Path.Combine(dir.FullName, "host-setup.token");
            Assert.That(WebsiteKeyFile.TryWriteAtomic(tokenPath, "synthetic-test-token"), Is.True);
            AssertRestrictedFile(tokenPath);

            var settingsPath = Path.Combine(dir.FullName, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings { DatabasePassword = "synthetic-db-password" });
            AssertRestrictedFile(settingsPath);

            var statePath = Path.Combine(dir.FullName, "shared-state.json");
            SharedStateFile.Replace(statePath, "{\"secret\":\"example\"}", restrictOwnerOnly: true);
            AssertRestrictedFile(statePath);

            var createdPath = Path.Combine(dir.FullName, "created-owner-only.txt");
            using (var fs = OwnerOnlyFilePermissions.CreateOwnerOnlyFile(createdPath))
            {
                AssertRestrictedFile(createdPath);
                var data = "pre-write-acl"u8;
                fs.Write(data);
            }

            AssertRestrictedFile(createdPath);
            Assert.Throws<IOException>(() => OwnerOnlyFilePermissions.CreateOwnerOnlyFile(createdPath));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static void AssertRestrictedFile(string path)
    {
        Assert.That(File.Exists(path), Is.True);
        if (OperatingSystem.IsWindows())
        {
            AssertWindowsOwnerAndSystemOnly(path);
        }
        else
        {
            Assert.That(File.GetUnixFileMode(path), Is.EqualTo(OwnerOnlyFilePermissions.OwnerOnlyFileMode));
        }
    }

    [SupportedOSPlatform("windows")]
    private static void AssertWindowsOwnerAndSystemOnly(string path)
    {
        var security = new FileInfo(path).GetAccessControl();
        Assert.That(security.AreAccessRulesProtected, Is.True, $"Inheritance must be protected on {path}");

        var ownerSid = WindowsIdentity.GetCurrent().User!;
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var everyoneSid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var usersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();

        Assert.That(rules.Any(r => r.IdentityReference.Equals(ownerSid) && r.FileSystemRights.HasFlag(FileSystemRights.FullControl) && r.AccessControlType == AccessControlType.Allow), Is.True);
        Assert.That(rules.Any(r => r.IdentityReference.Equals(systemSid) && r.FileSystemRights.HasFlag(FileSystemRights.FullControl) && r.AccessControlType == AccessControlType.Allow), Is.True);
        Assert.That(rules.Any(r => r.IdentityReference.Equals(everyoneSid) || r.IdentityReference.Equals(usersSid)), Is.False, "Everyone and Users must have no ACL rules.");
        Assert.That(rules.All(r => r.IdentityReference.Equals(ownerSid) || r.IdentityReference.Equals(systemSid)), Is.True);
    }
}
