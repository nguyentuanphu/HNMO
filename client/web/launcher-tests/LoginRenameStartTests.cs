// <copyright file="LoginRenameStartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <content>
/// The changes of login names (i404) at a start: with the real launcher and PostgreSQL, and a small program in place of
/// the game server. The change itself is tested with the server's own code (LoginNameRunPostgresTests).
/// </content>
public sealed partial class WorldDataMoveRealPostgresTests
{
    /// <summary>A change which waits is carried out after a backup and before any program starts, also in the new mode, and only once.</summary>
    /// <param name="isNewMode">Whether each season has its own program.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ALoginNameIsChangedBeforeAnySeasonOpensAsync(bool isNewMode)
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.Options.MovesWorldData = isNewMode;
        if (isNewMode)
        {
            await host.StartAsync().ConfigureAwait(false);
            await host.StopAsync().ConfigureAwait(false);
            host.ClearEvents();
        }

        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Has.None.StartsWith("RENAME"), "nothing waits");
        await host.StopAsync().ConfigureAwait(false);
        host.ClearEvents();

        LoginRenameRequests.TryAdd(host.SaveDir, "anna", "berta", "admin", DateTime.UtcNow);
        await host.StartAsync().ConfigureAwait(false);
        var request = LoginRenameRequests.Read(host.SaveDir).Single();
        var backups = Directory.GetFiles(Path.Combine(host.SaveDir, "backups")).Select(Path.GetFileName);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events()[0], Does.StartWith("RENAME hnmo-backup-"));
            Assert.That(host.Events().Skip(1), Is.EquivalentTo(isNewMode ? new[] { "START shared", "START s6", "START s9" } : ["START s6", "START s9"]));
            Assert.That(request.State, Is.EqualTo(LoginRenameState.Done));
            Assert.That(backups, Does.Contain(host.Events()[0]["RENAME ".Length..]));
            Assert.That(ControlOperations.BackupArchiveContainsDatabaseSql(host.SaveDir, host.Events()[0]["RENAME ".Length..]), Is.True);
            Assert.That(Directory.GetFiles(host.SaveDir, "*.tmp"), Is.Empty);
        });
        await host.StopAsync().ConfigureAwait(false);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Has.None.StartsWith("RENAME"));
    }

    /// <summary>When the backup fails, the server program is told so, and the seasons open with the old name.</summary>
    [Test]
    public async Task WithoutABackupTheOldLoginNameStaysAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.Options.MovesWorldData = false;
        LoginRenameRequests.TryAdd(host.SaveDir, "anna", "berta", "admin", DateTime.UtcNow);

        // A file is where the folder of the backups should be.
        var backups = Path.Combine(host.SaveDir, "backups");
        if (Directory.Exists(backups))
        {
            Directory.Delete(backups, recursive: true);
        }

        await File.WriteAllTextAsync(backups, string.Empty).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events()[0], Is.EqualTo("RENAME -"));
            Assert.That(host.Events().Skip(1), Is.EquivalentTo(new[] { "START s6", "START s9" }));
        });
    }

    /// <summary>
    /// HNMO ended in the middle of the change, or the list is damaged: no season opens, not even a single one, and the host
    /// reads why. The next start finishes it, without another backup.
    /// </summary>
    /// <param name="behavior">What the server program does.</param>
    /// <param name="key">The reason which the host gets.</param>
    [TestCase("running", "loginRenameUnfinished")]
    [TestCase("damaged", "loginRenamesDamaged")]
    public async Task NoSeasonOpensWithAHalfChangedLoginNameAsync(string behavior, string key)
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.Options.MovesWorldData = false;
        LoginRenameRequests.TryAdd(host.SaveDir, "anna", "berta", "admin", DateTime.UtcNow);
        var waiting = await File.ReadAllTextAsync(Path.Combine(host.SaveDir, LoginRenameRequests.FileName)).ConfigureAwait(false);
        host.WriteServerFile("rename.txt", behavior);

        var (ok, error) = await host.Launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(error, Does.Contain("The seasons stay closed").And.Contain("Các season tạm đóng"));
            Assert.That(host.Events(), Has.None.StartsWith("START"));
        });
        var (single, singleError) = await host.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(single, Is.False);
            Assert.That(singleError, Does.Contain(key == "loginRenamesDamaged" ? "can't read" : "was interrupted"));
            Assert.That(host.Events(), Has.None.StartsWith("START"));
        });

        if (behavior == "damaged")
        {
            await File.WriteAllTextAsync(Path.Combine(host.SaveDir, LoginRenameRequests.FileName), waiting).ConfigureAwait(false);
        }

        File.Delete(Path.Combine(host.ServerDir, "rename.txt"));
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events()[0], behavior == "damaged" ? Does.StartWith("RENAME hnmo-backup-") : Is.EqualTo("RENAME -"));
            Assert.That(host.Events().Skip(1), Is.EquivalentTo(new[] { "START s6", "START s9" }));
        });
    }

    /// <summary>A server program which can't do it (it crashes before it begins) costs the host nothing: the change still waits.</summary>
    [Test]
    public async Task ACrashBeforeTheChangeOpensTheSeasonsAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.Options.MovesWorldData = false;
        LoginRenameRequests.TryAdd(host.SaveDir, "anna", "berta", "admin", DateTime.UtcNow);
        host.WriteServerFile("rename.txt", "crash");
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events().Skip(1), Is.EquivalentTo(new[] { "START s6", "START s9" }));
            Assert.That(LoginRenameRequests.Read(host.SaveDir).Single().State, Is.EqualTo(LoginRenameState.Waiting));
        });
    }

    /// <summary>The backup from before is the way out of an interrupted change: all accounts have one name again, and the seasons open.</summary>
    [Test]
    public async Task ARestoredBackupEndsAnInterruptedChangeAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.Options.MovesWorldData = false;
        await host.Launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
        var backup = await host.BackUpAsync(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero)).ConfigureAwait(false);
        LoginRenameRequests.TryAdd(host.SaveDir, "anna", "berta", "admin", DateTime.UtcNow);
        host.WriteServerFile("rename.txt", "running");
        var (ok, _) = await host.Launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(ok, Is.False);

        await host.RestoreAsync(backup).ConfigureAwait(false);
        var request = LoginRenameRequests.Read(host.SaveDir).Single();
        Assert.That((request.State, request.Reason), Is.EqualTo((LoginRenameState.Refused, LoginRenameReason.Restored)));
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Is.EquivalentTo(new[] { "START s6", "START s9" }));
    }
}
