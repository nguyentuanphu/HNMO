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
}
