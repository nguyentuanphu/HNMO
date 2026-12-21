using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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

    [Test]
    public void BuildLinuxSystemdUnit_ConfiguresGracefulStopTimeoutAndMixedKillMode()
    {
        var root = "/opt/hnmo";
        var exe = "/opt/hnmo/HNMO";

        var unit = ControlEndpoints.BuildLinuxSystemdUnit(root, exe);

        Assert.That(unit, Does.Contain("[Service]"));
        Assert.That(unit, Does.Contain("TimeoutStopSec=200\n"));
        Assert.That(unit, Does.Contain("KillMode=mixed\n"));
    }

    [Test]
    public void HnmoWindowsServiceLifetime_EnablesShutdownPreshutdownAndAdditionalTime()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("WindowsServiceLifetime requires Windows.");
            return;
        }

        Assert.That(HNMO.Web.HnmoWindowsServiceLifetime.GracefulShutdownAdditionalTimeMs, Is.EqualTo(200_000));
        Assert.That(HNMO.Web.HnmoWindowsServiceLifetime.ShouldTriggerPreshutdownStop(HNMO.Web.HnmoWindowsServiceLifetime.ServiceControlPreshutdown), Is.True);
        Assert.That(HNMO.Web.HnmoWindowsServiceLifetime.ShouldTriggerPreshutdownStop(128), Is.False);

        using var lifetime = new HNMO.Web.HnmoWindowsServiceLifetime(
            new StubHostEnvironment(),
            new StubApplicationLifetime(),
            NullLoggerFactory.Instance,
            Options.Create(new HostOptions { ShutdownTimeout = TimeSpan.FromSeconds(200) }),
            Options.Create(new WindowsServiceLifetimeOptions { ServiceName = "HNMO" }));

        Assert.That(lifetime.CanShutdown, Is.True);
        Assert.That(HNMO.Web.HnmoWindowsServiceLifetime.HasPreshutdownFlag(lifetime), Is.True);

        var services = new ServiceCollection();
        services.AddSingleton<IHostLifetime, WindowsServiceLifetime>();
        HNMO.Web.HnmoWindowsServiceLifetime.ReplaceHostLifetime(services);
        Assert.That(services.Single(d => d.ServiceType == typeof(IHostLifetime)).ImplementationType, Is.EqualTo(typeof(HNMO.Web.HnmoWindowsServiceLifetime)));
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "HNMO";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubApplicationLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
