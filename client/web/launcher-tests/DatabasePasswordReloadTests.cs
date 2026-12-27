// <copyright file="DatabasePasswordReloadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Verifies that when the host changes the database password in <c>save/hnmo-settings.json</c> without
/// restarting <see cref="GameLauncher"/>, manual season restarts and crash auto-restarts across all four
/// seasons (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) pick up the new password instead of sticking
/// to the stale <c>options.DatabasePassword</c> / <c>DB_ADMIN_PW</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DatabasePasswordReloadTests
{
    private const string OldPassword = "old-db-password-1";
    private const string NewPassword = "new-db-password-2";

    /// <summary>
    /// Starts all four seasons with <see cref="OldPassword"/>, updates <c>hnmo-settings.json</c> to
    /// <see cref="NewPassword"/> without restarting the launcher, and verifies both manual season restart
    /// and crash auto-restart spawn the season with the updated password (and no stale <c>DB_ADMIN_PW</c>).
    /// </summary>
    /// <param name="season">The season key to test.</param>
    /// <returns>The test task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public async Task SeasonRestartAndCrashAutoRestart_UseUpdatedPasswordWithoutLauncherRestartAsync(string season)
    {
        var previousDbAdminPw = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
        Environment.SetEnvironmentVariable("DB_ADMIN_PW", null);
        try
        {
            await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
                s6Enabled: true,
                s9Enabled: true,
                arenaEnabled: true,
                classicEnabled: true).ConfigureAwait(false);

            var settingsPath = env.Options.SettingsFilePath!;
            var initialSettings = HostSettingsStore.TryLoad(settingsPath)!;
            initialSettings.DatabasePassword = OldPassword;
            HostSettingsStore.Save(settingsPath, initialSettings);
            env.Options.DatabasePassword = OldPassword;

            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = true,
                MaxCrashRestartsPerHour = 10,
                CrashRestartDelaySeconds = 0,
            });

            var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
            if (startOutcome.State == RealmOperationState.Accepted
                && !string.IsNullOrWhiteSpace(startOutcome.OperationId))
            {
                var startDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
                while (startOutcome.State == RealmOperationState.Accepted
                       && DateTime.UtcNow < startDeadline)
                {
                    await Task.Delay(100).ConfigureAwait(false);
                    startOutcome = env.Launcher.GetOperationSnapshot(startOutcome.OperationId) ?? startOutcome;
                }
            }

            Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), startOutcome.MessageEn);

            var initialPid = await env.ReadCurrentPidAsync(season).ConfigureAwait(false);
            var initialEvents = await env.ReadEventsAsync(season).ConfigureAwait(false);
            Assert.That(
                initialEvents,
                Has.Some.EqualTo($"DB_ENV:{initialPid}:<unset>:{OldPassword}"),
                $"Expected initial {season} launch to read {OldPassword} via HNMO_SETTINGS_FILE without stale DB_ADMIN_PW.");

            // Simulate AdminPanel changing the database password on disk without restarting GameLauncher.
            var updatedSettings = HostSettingsStore.TryLoad(settingsPath)!;
            updatedSettings.DatabasePassword = NewPassword;
            HostSettingsStore.Save(settingsPath, updatedSettings);

            Assert.That(env.Launcher.CurrentDatabasePassword(), Is.EqualTo(NewPassword));

            // 1. Season restart (manual restart of this season while launcher stays up).
            var restarted = await env.Launcher.RestartRealmAsync(season, CancellationToken.None).ConfigureAwait(false);
            Assert.That(restarted, Is.True, $"RestartRealmAsync({season}) must succeed.");

            var restartedPid = await env.ReadNewPidAsync(season, initialPid).ConfigureAwait(false);
            var restartEvents = await env.ReadEventsAsync(season).ConfigureAwait(false);
            Assert.That(
                restartEvents,
                Has.Some.EqualTo($"DB_ENV:{restartedPid}:<unset>:{NewPassword}"),
                $"Restarted {season} must see {NewPassword} without restarting launcher.");

            // 2. Crash auto-restart (process dies unexpectedly -> launcher respawns it).
            using (var proc = Process.GetProcessById(restartedPid))
            {
                proc.Kill(entireProcessTree: true);
                await proc.WaitForExitAsync().ConfigureAwait(false);
            }

            await WaitForCrashIncidentAsync(env.SaveDir).ConfigureAwait(false);
            if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
            {
                await env.Launcher.TryAutoRestartPrimaryForTestAsync().ConfigureAwait(false);
            }
            else
            {
                await env.Launcher.TryAutoRestartSecondaryForTestAsync(season).ConfigureAwait(false);
            }

            var crashRestartedPid = await env.ReadNewPidAsync(season, restartedPid).ConfigureAwait(false);
            var crashEvents = await env.ReadEventsAsync(season).ConfigureAwait(false);
            Assert.That(
                crashEvents,
                Has.Some.EqualTo($"DB_ENV:{crashRestartedPid}:<unset>:{NewPassword}"),
                $"Crash-restarted {season} must see {NewPassword} without restarting launcher.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", previousDbAdminPw);
        }
    }

    /// <summary>
    /// Verifies that when no live settings file carries the password, <see cref="GameLauncher.ApplyChildDatabaseEnvironment"/>
    /// still propagates the current live password rather than an older startup value.
    /// </summary>
    [Test]
    public void ApplyChildDatabaseEnvironment_UsesUpdatedPasswordWhenNoSettingsFileExists()
    {
        var previousDbAdminPw = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
        Environment.SetEnvironmentVariable("DB_ADMIN_PW", null);
        var rootDir = Path.Combine(Path.GetTempPath(), $"hnmo-pw-child-env-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(rootDir, "save"));
        try
        {
            var settingsPath = Path.Combine(rootDir, "save", HostSettingsStore.FileName);
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = Path.Combine(rootDir, "save"),
                ServerPath = Path.Combine(rootDir, "server"),
                SettingsFilePath = settingsPath,
                DatabasePassword = OldPassword,
            };
            var launcher = new GameLauncher(options, rootDir, new TestLifetime(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLauncher>.Instance);

            var env = new Dictionary<string, string?>(StringComparer.Ordinal);
            launcher.ApplyChildDatabaseEnvironment(env);
            Assert.That(env["DB_ADMIN_PW"], Is.EqualTo(OldPassword));

            // Write settings file later without restarting launcher: child env switches away from stale DB_ADMIN_PW.
            HostSettingsStore.Save(settingsPath, new HostSettings { DatabasePassword = NewPassword });
            launcher.ApplyChildDatabaseEnvironment(env);
            Assert.That(env.ContainsKey("DB_ADMIN_PW"), Is.False);
            Assert.That(launcher.CurrentDatabasePassword(), Is.EqualTo(NewPassword));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", previousDbAdminPw);
            try
            {
                Directory.Delete(rootDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Verifies that when <c>hnmo-settings.json</c> and <see cref="LauncherOptions.DatabasePassword"/> already
    /// differ at startup (e.g. a caller overriding the default file password), <see cref="GameLauncher"/> keeps
    /// the option password — even across unrelated saves — until the file's password actually changes later.
    /// </summary>
    [Test]
    public void CurrentDatabasePassword_WhenFileAndOptionDifferFromStart_KeepsOptionUntilFileChanges()
    {
        var previousDbAdminPw = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
        Environment.SetEnvironmentVariable("DB_ADMIN_PW", null);
        var rootDir = Path.Combine(Path.GetTempPath(), "hnmo-dbpw-differ-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        try
        {
            var settingsPath = Path.Combine(rootDir, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings { DatabasePassword = "default-file-password" });
            var options = new LauncherOptions
            {
                SettingsFilePath = settingsPath,
                DatabasePassword = OldPassword,
            };
            var launcher = new GameLauncher(options, rootDir, new TestLifetime(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLauncher>.Instance);

            var env = new Dictionary<string, string?>(StringComparer.Ordinal);
            Assert.That(launcher.CurrentDatabasePassword(), Is.EqualTo(OldPassword));
            launcher.ApplyChildDatabaseEnvironment(env);
            Assert.That(env["DB_ADMIN_PW"], Is.EqualTo(OldPassword));

            // Unrelated save keeping the initial file password still preserves the differing option password.
            HostSettingsStore.Save(settingsPath, new HostSettings { DatabasePassword = "default-file-password", SeasonNineEnabled = true });
            Assert.That(launcher.CurrentDatabasePassword(), Is.EqualTo(OldPassword));

            // Updating the file's password while running switches to the new password.
            HostSettingsStore.Save(settingsPath, new HostSettings { DatabasePassword = NewPassword, SeasonNineEnabled = true });
            Assert.That(launcher.CurrentDatabasePassword(), Is.EqualTo(NewPassword));
            launcher.ApplyChildDatabaseEnvironment(env);
            Assert.That(env.ContainsKey("DB_ADMIN_PW"), Is.False);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", previousDbAdminPw);
            try
            {
                Directory.Delete(rootDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task WaitForCrashIncidentAsync(string saveDir)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (CrashWatchStore.ListIncidents(saveDir).Count > 0)
            {
                return;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        throw new AssertionException("Timed out waiting for CrashWatchStore to record crash incident.");
    }

    private sealed class TestLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
