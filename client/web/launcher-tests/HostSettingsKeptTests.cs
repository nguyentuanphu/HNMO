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

    /// <summary>The season switch of the HNMO window says why it can't save, and doesn't save the settings from before.</summary>
    [Test]
    public async Task SeasonSwitchKeepsTheFileAsync()
    {
        HostSettingsStore.Save(this._path, new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true });
        Assert.That(HostSettingsStore.TryLoad(this._path), Is.Not.Null);
        await File.WriteAllTextAsync(this._path, "{").ConfigureAwait(false);

        var decision = await HostWindowSupport.ApplyAsync(
            this._path,
            "classic",
            enabled: false,
            new HNMO.Integrity.SeasonAdmissionService(this._folder),
            () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            seasonNineDataAvailable: true,
            null,
            CancellationToken.None).ConfigureAwait(false);

        Assert.That(decision.Allowed, Is.False);
        Assert.That(decision.ReasonKey, Is.EqualTo("settingsUnreadable"));
        Assert.That(decision.ReasonEn, Is.EqualTo(HostSettingsUnreadableException.En));
        Assert.That(decision.ReasonVi, Is.EqualTo(HostSettingsUnreadableException.Vi));
        Assert.That(await File.ReadAllTextAsync(this._path).ConfigureAwait(false), Is.EqualTo("{"));
    }

    /// <summary>The settings file is in use for a moment when a refused season goes back: the way back waits for it.</summary>
    [Test]
    public async Task SeasonGoesBackWhenTheFileIsHeldForAMomentAsync()
    {
        HostSettingsStore.Save(this._path, new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true });
        var free = Task.CompletedTask;

        var decision = await this.TurnClassicOffAsync(() =>
        {
            var hold = new FileStream(this._path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            free = Task.Run(async () =>
            {
                await Task.Delay(400).ConfigureAwait(false);
                await hold.DisposeAsync().ConfigureAwait(false);
            });
        }).ConfigureAwait(false);

        await free.ConfigureAwait(false);
        Assert.That((decision.Allowed, decision.ReasonEn, decision.ReasonVi), Is.EqualTo((false, "Refused", "Từ chối")));
        Assert.That(HostSettingsStore.TryLoad(this._path)!.ClassicEnabled, Is.True);
    }

    /// <summary>When a refused season can't go back, the host reads the reason of the refusal and that the switch is still changed.</summary>
    [Test]
    public async Task SeasonWhichCantGoBackIsSaidAsync()
    {
        HostSettingsStore.Save(this._path, new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true });

        var decision = await this.TurnClassicOffAsync(() => File.WriteAllText(this._path, "{")).ConfigureAwait(false);

        Assert.That(decision.Allowed, Is.False);
        Assert.That(decision.ReasonEn, Does.StartWith("Refused").And.Contain(HostSettingsStore.FileName));
        Assert.That(decision.ReasonVi, Does.StartWith("Từ chối").And.Contain(HostSettingsStore.FileName));
        Assert.That(await File.ReadAllTextAsync(this._path).ConfigureAwait(false), Is.EqualTo("{"));
    }

    /// <summary>The launcher puts the file back before it starts a game server, which would write default settings.</summary>
    [Test]
    public void GameServerStartsWithTheHostsFile()
    {
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123, DatabasePassword = "mine" });
        var content = File.ReadAllText(this._path);
        File.Delete(this._path);
        var environment = new Dictionary<string, string?>();

        GameLauncher.HandOverSettingsFile(environment, this._path, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        Assert.That(environment[HostSettingsStore.EnvironmentVariableName], Is.EqualTo(this._path));
        Assert.That(File.ReadAllText(this._path), Is.EqualTo(content));
    }

    private Task<HostWindowRealmSwitchDecision> TurnClassicOffAsync(Action whenSynced) =>
        HostWindowSupport.ApplyAsync(
            this._path,
            "classic",
            enabled: false,
            new HNMO.Integrity.SeasonAdmissionService(this._folder),
            () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            seasonNineDataAvailable: true,
            _ =>
            {
                whenSynced();
                return Task.FromResult(new RealmActionOutcome(false, 409, "refused", "Refused", "Từ chối"));
            },
            CancellationToken.None);

    /// <summary>
    /// An update isn't installed while the settings file can't be read, and doesn't go back because of it: the version it
    /// would go back to may write default settings over the file, or can't read it either.
    /// </summary>
    /// <param name="damagedBefore">Whether the file is damaged before the installation, or when the new version starts.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task UpdateLeavesTheUnreadableFileAloneAsync(bool damagedBefore)
    {
        var (exitCode, starts) = await this.UpdateAsync(damagedBefore ? "{" : "{}", file => File.WriteAllText(file, "{")).ConfigureAwait(false);
        var save = Path.Combine(this._folder, "save");
        var settings = Path.Combine(save, HostSettingsStore.FileName);
        var version = Path.Combine(this._folder, "version.json");

        Assert.That(exitCode, Is.Not.Zero);
        Assert.That(starts, Is.EqualTo(1), "HNMO starts once and says there what to do");
        Assert.That(await File.ReadAllTextAsync(settings).ConfigureAwait(false), Is.EqualTo("{"));
        Assert.That(await File.ReadAllTextAsync(version).ConfigureAwait(false), Does.Contain(damagedBefore ? "1.0.8" : "1.0.9"));
        Assert.That(UpdateApplier.CheckPending(this._folder).Folder, Is.Null, "nothing goes back at the next start");
        var last = await File.ReadAllTextAsync(Path.Combine(save, "updates", "last.json")).ConfigureAwait(false);
        Assert.That(last, Does.Contain("failed").And.Contain(HostSettingsStore.FileName));
    }

    /// <summary>An update doesn't stop a running HNMO while the file is damaged: no version would start with it.</summary>
    [Test]
    public async Task UpdateDoesNotStopHnmoWithADamagedFileAsync()
    {
        var save = Directory.CreateDirectory(Path.Combine(this._folder, "save")).FullName;
        await File.WriteAllTextAsync(Path.Combine(this._folder, "manifest.json"), "{}").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(save, HostSettingsStore.FileName), "{ \"AdminPort\": \"81x\" }").ConfigureAwait(false);
        var updater = new HnmoUpdater(this._folder, save, 8080, 8095, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
        var stopped = false;

        var (ok, message) = updater.Start(() =>
        {
            stopped = true;
            return Task.CompletedTask;
        });

        Assert.That((ok, message, stopped), Is.EqualTo((false, HostSettingsUnreadableException.Both, false)));
    }

    /// <summary>
    /// The new version doesn't start for a reason of its own while another program holds the settings file for a moment: HNMO
    /// goes back to the old version.
    /// </summary>
    [Test]
    public async Task UpdateGoesBackWhenTheFileIsOnlyHeldForAMomentAsync()
    {
        if (!OperatingSystem.IsWindows() && Environment.UserName == "root")
        {
            Assert.Ignore("root can read every file");
        }

        var (exitCode, starts) = await this.UpdateAsync("{}", settings => HoldForAMoment(settings)).ConfigureAwait(false);

        Assert.That(exitCode, Is.Not.Zero);
        Assert.That(starts, Is.EqualTo(2), "the new version, then the old one");
        Assert.That(await File.ReadAllTextAsync(Path.Combine(this._folder, "version.json")).ConfigureAwait(false), Does.Contain("1.0.8"));
    }

    private static void HoldForAMoment(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            _ = Task.Delay(3000).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);
            return;
        }

        File.SetUnixFileMode(file, UnixFileMode.None);
        _ = Task.Delay(3000).ContinueWith(_ => File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite), TaskScheduler.Default);
    }

    /// <summary>Installs 1.0.9 over 1.0.8 in a small folder; the new version never answers.</summary>
    private async Task<(int ExitCode, int Starts)> UpdateAsync(string content, Action<string> whenStarted)
    {
        var save = Directory.CreateDirectory(Path.Combine(this._folder, "save")).FullName;
        var update = Directory.CreateDirectory(Path.Combine(save, "updates", "1.0.9")).FullName;
        var stage = Directory.CreateDirectory(Path.Combine(update, "stage")).FullName;
        var settings = Path.Combine(save, HostSettingsStore.FileName);
        var version = Path.Combine(this._folder, "version.json");
        await File.WriteAllTextAsync(version, "{\"version\":\"1.0.8\"}").ConfigureAwait(false);
        await File.WriteAllTextAsync(settings, content).ConfigureAwait(false);
        var newVersion = System.Text.Encoding.UTF8.GetBytes("{\"version\":\"1.0.9\"}");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(newVersion));
        await File.WriteAllBytesAsync(Path.Combine(stage, hash), newVersion).ConfigureAwait(false);
        var plan = new UpdatePlan(
            Root: this._folder,
            FromVersion: "1.0.8",
            ToVersion: "1.0.9",
            StagingFolder: stage,
            BackupFolder: Path.Combine(update, "backup"),
            Copies: [new UpdateFile("version.json", newVersion.LongLength, hash)],
            Removes: [],
            BackupZip: null,
            WebPort: FreePort(),
            AdminPort: FreePort());
        var planFile = Path.Combine(update, "plan.json");
        await File.WriteAllTextAsync(planFile, System.Text.Json.JsonSerializer.Serialize(plan)).ConfigureAwait(false);
        var (timeout, start) = (UpdateApplier.StartTimeout, UpdateApplier.StartHnmoForTests);
        var starts = 0;
        UpdateApplier.StartTimeout = TimeSpan.FromMilliseconds(500);
        UpdateApplier.StartHnmoForTests = _ =>
        {
            starts++;
            if (starts == 1)
            {
                whenStarted(settings);
            }
        };
        try
        {
            using var ended = Process.Start(new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true })!;
            await ended.WaitForExitAsync().ConfigureAwait(false);

            return (await UpdateApplier.RunAsync(planFile, ended.Id).ConfigureAwait(false), starts);
        }
        finally
        {
            (UpdateApplier.StartTimeout, UpdateApplier.StartHnmoForTests) = (timeout, start);
        }
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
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
