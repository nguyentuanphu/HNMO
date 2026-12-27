// <copyright file="PortOwnerListeningPidTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>Verifies real listening-port PID resolution and folder-ownership checks across OSes.</summary>
[TestFixture]
public sealed class PortOwnerListeningPidTests
{
    [Test]
    public void ListeningPidFromLsof_ParsesMacOsLsofOutputRobustly()
    {
        Assert.That(PortOwner.ListeningPidFromLsof("\r\n  \n 4231 \r\n 9999\n"), Is.EqualTo(4231));
        Assert.That(PortOwner.ListeningPidFromLsof("8123"), Is.EqualTo(8123));
        Assert.That(PortOwner.ListeningPidFromLsof("0\n-1\nnot-a-pid\n"), Is.Null);
        Assert.That(PortOwner.ListeningPidFromLsof(string.Empty), Is.Null);
        Assert.That(PortOwner.ListeningPidFromLsof(null), Is.Null);
    }

    [Test]
    public void ListeningPidFromNetstat_IgnoresZeroPidAndMatchesExactIpv4OrIpv6ListenerPort()
    {
        const string sample = """
              TCP    0.0.0.0:44406          0.0.0.0:0              LISTENING       0
              TCP    [::]:44406             [::]:0                 LISTENING       5678
              TCP    127.0.0.1:4440         0.0.0.0:0              LISTENING       1111
            """;
        Assert.That(PortOwner.ListeningPidFromNetstat(sample, 44406), Is.EqualTo(5678));
        Assert.That(PortOwner.ListeningPidFromNetstat(sample, 4440), Is.EqualTo(1111));
        Assert.That(PortOwner.ListeningPidFromNetstat(sample, 44407), Is.Null);
    }

    [Test]
    public void ListeningPid_FindsLiveLocalhostTcpListenerAndReturnsNullOnClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var pid = PortOwner.ListeningPid(port);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            Assert.That(pid, Is.EqualTo(Environment.ProcessId));
            Assert.That(PortOwner.Describe(port), Does.Contain($"PID {Environment.ProcessId}"));
        }

        Assert.That(PortOwner.ListeningPid(0), Is.Null);
        Assert.That(PortOwner.ListeningPid(70000), Is.Null);
    }

    [Test]
    public void IsPidOwnedByFolder_DistinguishesProcessUnderRootFromSavePostgresAndOtherFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-own-" + Guid.NewGuid().ToString("N"));
        try
        {
            var source = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "ping.exe") : "/bin/sleep";
            var arguments = OperatingSystem.IsWindows() ? new[] { "-n", "60", "127.0.0.1" } : ["60"];

            Process SpawnIn(string subFolder)
            {
                var dir = Path.Combine(root, subFolder);
                Directory.CreateDirectory(dir);
                var target = Path.Combine(dir, Path.GetFileName(source));
                File.Copy(source, target, overwrite: true);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }

                var psi = new ProcessStartInfo(target) { UseShellExecute = false, RedirectStandardOutput = true };
                foreach (var a in arguments)
                {
                    psi.ArgumentList.Add(a);
                }

                return Process.Start(psi)!;
            }

            using var webProc = SpawnIn("web");
            try
            {
                Assert.That(PortOwner.IsPidOwnedByFolder(webProc.Id, root), Is.True);
                Assert.That(PortOwner.IsPidOwnedByFolder(webProc.Id, root + "-other"), Is.False);
            }
            finally
            {
                webProc.Kill();
                webProc.WaitForExit();
            }

            using var pgProc = SpawnIn("postgres");
            try
            {
                Assert.That(PortOwner.IsPidOwnedByFolder(pgProc.Id, root), Is.False);
            }
            finally
            {
                pgProc.Kill();
                pgProc.WaitForExit();
            }

            Assert.That(PortOwner.IsPidOwnedByFolder(Environment.ProcessId, root), Is.False);
            Assert.That(PortOwner.IsPidOwnedByFolder(-1, root), Is.False);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void IsPidOwnedByFolder_ResolvesSymlinksOnBothSidesAndRejectsEscapingAndSamePrefixPaths()
    {
        if (OperatingSystem.IsWindows())
        {
            var samplePath = Path.Combine(Path.GetTempPath(), "hnmo", "web", "app.exe");
            Assert.That(PortOwner.NormalizePathForComparison(samplePath), Is.EqualTo(Path.GetFullPath(samplePath)));
            return;
        }

        var baseDir = Path.Combine(Path.GetTempPath(), "hnmo-sym-" + Guid.NewGuid().ToString("N"));
        var realRoot = Path.Combine(baseDir, "hnmo");
        var samePrefixOutside = Path.Combine(baseDir, "hnmo-other");
        var symlinkRoot = Path.Combine(baseDir, "hnmo-link");
        var source = "/bin/sleep";

        try
        {
            var webDir = Path.Combine(realRoot, "web");
            var outsideWebDir = Path.Combine(samePrefixOutside, "web");
            Directory.CreateDirectory(webDir);
            Directory.CreateDirectory(outsideWebDir);
            Directory.CreateSymbolicLink(symlinkRoot, realRoot);

            var insideExe = Path.Combine(webDir, "sleep");
            var outsideExe = Path.Combine(outsideWebDir, "sleep");
            File.Copy(source, insideExe, overwrite: true);
            File.Copy(source, outsideExe, overwrite: true);
            File.SetUnixFileMode(insideExe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(outsideExe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var escapeLink = Path.Combine(webDir, "escape-sleep");
            File.CreateSymbolicLink(escapeLink, outsideExe);

            using (var insideProc = Process.Start(new ProcessStartInfo(insideExe, "60") { UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                try
                {
                    Assert.That(PortOwner.IsPidOwnedByFolder(insideProc.Id, symlinkRoot), Is.True);
                    Assert.That(PortOwner.IsPidOwnedByFolder(insideProc.Id, samePrefixOutside), Is.False);
                }
                finally
                {
                    insideProc.Kill();
                    insideProc.WaitForExit();
                }
            }

            using (var outsideProc = Process.Start(new ProcessStartInfo(outsideExe, "60") { UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                try
                {
                    Assert.That(PortOwner.IsPidOwnedByFolder(outsideProc.Id, realRoot), Is.False);
                    Assert.That(PortOwner.IsPidOwnedByFolder(outsideProc.Id, symlinkRoot), Is.False);
                }
                finally
                {
                    outsideProc.Kill();
                    outsideProc.WaitForExit();
                }
            }

            using (var escapedProc = Process.Start(new ProcessStartInfo(escapeLink, "60") { UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                try
                {
                    Assert.That(PortOwner.IsPidOwnedByFolder(escapedProc.Id, realRoot), Is.False);
                    Assert.That(PortOwner.IsPidOwnedByFolder(escapedProc.Id, symlinkRoot), Is.False);
                }
                finally
                {
                    escapedProc.Kill();
                    escapedProc.WaitForExit();
                }
            }

            // Same-prefix directory comparison must not treat hnmo-other as inside hnmo.
            Assert.That(
                PortOwner.NormalizePathForComparison(outsideExe).StartsWith(
                    PortOwner.NormalizePathForComparison(realRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal),
                Is.False);

            // Symlink loop must terminate safely without throwing or hanging.
            var loopA = Path.Combine(baseDir, "loopA");
            var loopB = Path.Combine(baseDir, "loopB");
            File.CreateSymbolicLink(loopA, loopB);
            File.CreateSymbolicLink(loopB, loopA);
            Assert.DoesNotThrow(() => PortOwner.NormalizePathForComparison(loopA));
        }
        finally
        {
            if (Directory.Exists(baseDir))
            {
                Directory.Delete(baseDir, recursive: true);
            }
        }
    }
}
