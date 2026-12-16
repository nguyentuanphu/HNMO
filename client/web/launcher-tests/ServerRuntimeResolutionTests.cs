using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class ServerRuntimeResolutionTests
{
    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-runtime-res-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    [Test]
    public void ResolveServerInvocation_PrefersBundledRuntimeEvenWhenApphostExists()
    {
        var serverDir = Path.Combine(this._root, "server");
        Directory.CreateDirectory(serverDir);
        var dll = Path.Combine(serverDir, "HNMO.Startup.dll");
        var apphost = Path.Combine(serverDir, OperatingSystem.IsWindows() ? "HNMO.Startup.exe" : "HNMO.Startup");
        File.WriteAllText(dll, string.Empty);
        File.WriteAllText(apphost, string.Empty);

        var rid = CurrentHostRid();
        var runtimeDir = Path.Combine(this._root, "runtime", rid);
        Directory.CreateDirectory(runtimeDir);
        var dotnet = Path.Combine(runtimeDir, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        File.WriteAllText(dotnet, string.Empty);

        var (program, arguments, bundledDir) = GameLauncher.ResolveServerInvocation(serverDir, "HNMO.Startup", null);

        Assert.That(program, Is.EqualTo(dotnet));
        Assert.That(arguments[0], Is.EqualTo(dll));
        Assert.That(bundledDir, Is.EqualTo(runtimeDir));
    }

    [Test]
    public void ResolveServerInvocation_FallsBackToApphostWhenNoBundledRuntime()
    {
        var serverDir = Path.Combine(this._root, "server");
        Directory.CreateDirectory(serverDir);
        var apphost = Path.Combine(serverDir, OperatingSystem.IsWindows() ? "HNMO.Startup.exe" : "HNMO.Startup");
        File.WriteAllText(apphost, string.Empty);

        var (program, arguments, bundledDir) = GameLauncher.ResolveServerInvocation(serverDir, "HNMO.Startup", null);

        Assert.That(program, Is.EqualTo(apphost));
        Assert.That(arguments[0], Is.Not.EndsWith(".dll"));
        Assert.That(bundledDir, Is.Null);
    }

    private static string CurrentHostRid()
    {
        if (OperatingSystem.IsWindows()) return "win-x64";
        if (OperatingSystem.IsLinux()) return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64";
    }
}
