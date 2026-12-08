using System.IO;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class WindowsServiceModeTests
{
    [Test]
    public void BuildLaunchTarget_DirectExecutable_HasNoDllPrefix()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-root");
        var exe = Path.Combine(root, "web", "HNMO.exe");

        var (targetExe, argsPrefix) = ControlEndpoints.BuildLaunchTarget(root, exe);

        Assert.That(targetExe, Is.EqualTo(exe));
        Assert.That(argsPrefix, Is.Empty);
    }

    [Test]
    public void BuildLaunchTarget_DotnetHost_IncludesHnmoDllPrefix()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-root");
        var dotnet = Path.Combine(root, "runtime", "dotnet.exe");

        var (targetExe, argsPrefix) = ControlEndpoints.BuildLaunchTarget(root, dotnet);

        Assert.That(targetExe, Is.EqualTo(dotnet));
        Assert.That(argsPrefix, Is.EqualTo($"\"{Path.Combine(root, "HNMO.dll")}\" "));
    }

    [Test]
    public void BuildWindowsServiceBinPath_QuotesExeAndContentRootWithServiceFlag()
    {
        var root = Path.Combine(Path.GetTempPath(), "HNMO Folder");
        var exe = Path.Combine(root, "web", "HNMO.exe");

        var binPath = ControlEndpoints.BuildWindowsServiceBinPath(root, exe);

        Assert.That(binPath, Does.Contain($"\\\"{exe}\\\""));
        Assert.That(binPath, Does.Contain($"--contentRoot \\\"{root}\\\""));
        Assert.That(binPath, Does.EndWith("--service"));
    }
}
