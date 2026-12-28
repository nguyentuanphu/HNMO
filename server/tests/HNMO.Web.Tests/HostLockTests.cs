// <copyright file="HostLockTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostLock"/>.
/// </summary>
[TestFixture]
public sealed class HostLockTests
{
    private string _tempDir = null!;

    /// <summary>Creates a fresh temp directory for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-hostlock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up the temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Normal lock/unlock lifecycle persists on disk and survives a new <see cref="HostLock"/> instance.</summary>
    [Test]
    public void LockAndUnlockPersistAcrossInstances()
    {
        var path = Path.Combine(this._tempDir, "host-lock.json");
        var hostLock = new HostLock(path);
        Assert.That(hostLock.IsLocked, Is.False);

        Assert.That(hostLock.Lock(), Is.True);
        Assert.That(hostLock.IsLocked, Is.True);
        Assert.That(File.Exists(path), Is.True);

        var restarted = new HostLock(path);
        Assert.That(restarted.IsLocked, Is.True);

        Assert.That(restarted.Unlock(), Is.True);
        Assert.That(restarted.IsLocked, Is.False);
        Assert.That(File.Exists(path), Is.False);
    }

    /// <summary>A damaged lock file still keeps HNMO locked until <see cref="HostLock.Unlock"/> deletes it.</summary>
    [Test]
    public void DamagedLockFileStaysLockedUntilUnlocked()
    {
        var path = Path.Combine(this._tempDir, "host-lock.json");
        File.WriteAllText(path, "{corrupt json");
        var hostLock = new HostLock(path);

        Assert.That(hostLock.IsLocked, Is.True);
        Assert.That(hostLock.Unlock(), Is.True);
        Assert.That(hostLock.IsLocked, Is.False);
    }

    /// <summary>Unlocking when the parent directory does not exist succeeds cleanly.</summary>
    [Test]
    public void UnlockWhenDirectoryMissingReturnsTrue()
    {
        var path = Path.Combine(this._tempDir, "missing-dir", "host-lock.json");
        var hostLock = new HostLock(path);

        Assert.That(hostLock.IsLocked, Is.False);
        Assert.That(hostLock.Unlock(), Is.True);
        Assert.That(hostLock.IsLocked, Is.False);
    }

    /// <summary>When the lock file is held open exclusively, Unlock returns false and holds the unlocked in-memory state.</summary>
    [Test]
    [Platform("Win", Reason = "On Linux/macOS an open FileStream does not block File.Delete/unlink; mandatory file-share locks are Windows-only.")]
    public void UnlockWhenFileHeldReturnsFalseAndSetsUnsavedUnlockedState()
    {
        var path = Path.Combine(this._tempDir, "host-lock.json");
        File.WriteAllText(path, "{}");
        var hostLock = new HostLock(path);
        Assert.That(hostLock.IsLocked, Is.True);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(hostLock.Unlock(), Is.False);
            Assert.That(hostLock.IsLocked, Is.False);
        }
    }
}
