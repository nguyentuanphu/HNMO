using System.Diagnostics;
using System.Globalization;
using HNMO.Interfaces;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// The launcher never replaces the host's settings file with defaults: it refuses to start and says what to do.
/// </summary>
[TestFixture]
public class HostSettingsKeptTests
{
    private string _folder = null!;
    private string _path = null!;

    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-launcher-settings").FullName;
        this._path = Path.Combine(this._folder, HostSettingsStore.FileName);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, true);

    /// <summary>The real program, started with a damaged file.</summary>
    [Test]
    public async Task LauncherRefusesToStartAndKeepsTheFileAsync()
    {
        await File.WriteAllTextAsync(this._path, "{ \"WebPort\": 81").ConfigureAwait(false);
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        start.ArgumentList.Add(typeof(GameLauncher).Assembly.Location);
        start.ArgumentList.Add("--contentRoot");
        start.ArgumentList.Add(this._folder);
        start.ArgumentList.Add("--Launcher:Enabled=true");
        start.ArgumentList.Add($"--Launcher:SavePath={this._folder}");
        start.Environment[HostSettingsStore.EnvironmentVariableName] = this._path;
        start.Environment["HNMO_DEVELOPER_HUB"] = "off";
        using var launcher = Process.Start(start)!;
        var error = launcher.StandardError.ReadToEndAsync();
        _ = launcher.StandardOutput.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await launcher.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        finally
        {
            if (!launcher.HasExited)
            {
                launcher.Kill(true);
            }
        }

        Assert.That(launcher.ExitCode, Is.EqualTo(HostSettingsStore.UnreadableSettingsExitCode));
        Assert.That(await error.ConfigureAwait(false), Does.Contain("can't read the host's settings file"));
        Assert.That(await File.ReadAllTextAsync(this._path).ConfigureAwait(false), Is.EqualTo("{ \"WebPort\": 81"));
        var log = await File.ReadAllTextAsync(Path.Combine(this._folder, "logs", "launcher.log")).ConfigureAwait(false);
        Assert.That(log, Does.Contain(HostSettingsUnreadableException.En).And.Contain(HostSettingsUnreadableException.Vi));
    }

    /// <summary>The season list of the running web game keeps the file and the settings from before.</summary>
    [Test]
    public void SeasonListKeepsTheFile()
    {
        File.WriteAllText(this._path, "{");
        var options = new LauncherOptions { SettingsFilePath = this._path, SeasonSixEnabled = false, SeasonNineEnabled = true };

        var payload = System.Text.Json.JsonSerializer.Serialize(ControlEndpoints.BuildSeasonsPayload(options, null, null));

        Assert.That(File.ReadAllText(this._path), Is.EqualTo("{"));
        Assert.That(payload, Is.EqualTo(System.Text.Json.JsonSerializer.Serialize(ControlEndpoints.BuildSeasonsPayload(new LauncherOptions { SeasonSixEnabled = false, SeasonNineEnabled = true }, null, null))));
    }

    /// <summary>The tray says why and opens the launcher's log.</summary>
    [Test]
    public void TrayNamesTheSettingsFile()
    {
        Assert.That(HNMO.Tray.TrayState.SettingsUnreadableExitCode, Is.EqualTo(HostSettingsStore.UnreadableSettingsExitCode));
        foreach (var language in new[] { "en", "vi" })
        {
            var (text, log) = HNMO.Tray.TrayState.StoppedMessage(HostSettingsStore.UnreadableSettingsExitCode, CultureInfo.GetCultureInfo(language));
            Assert.That(text, Does.Contain(HostSettingsStore.FileName));
            Assert.That(log, Is.EqualTo("launcher.log"));
        }
    }
}
