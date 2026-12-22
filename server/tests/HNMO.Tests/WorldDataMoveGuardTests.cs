// <copyright file="WorldDataMoveGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Startup;

/// <summary>
/// Tests that this version doesn't start on game data which a newer version already moved.
/// </summary>
[TestFixture]
public sealed class WorldDataMoveGuardTests
{
    /// <summary>A completed move stops the start, with the text for the host and an exit code of its own.</summary>
    [Test]
    public void MovedDataStopsTheStart()
    {
        var refused = Assert.ThrowsAsync<StartupCancelledException>(() => Program.ThrowIfWorldDataMovedAsync(_ => Task.FromResult(true), "s6", "hnmo"))!;

        Assert.That(refused.ExitCode, Is.EqualTo(HostSettingsStore.NewerDataExitCode));
        Assert.That(refused.Message, Does.Contain(NewerDataText.En).And.Contain(NewerDataText.Vi));
        Assert.That(HostSettingsStore.NewerDataExitCode, Is.Not.EqualTo(HostSettingsStore.RestartExitCode));
    }

    /// <summary>Without a completed move, the server starts as before.</summary>
    [Test]
    public void DataWhichWasNotMovedStarts()
    {
        Assert.DoesNotThrowAsync(() => Program.ThrowIfWorldDataMovedAsync(_ => Task.FromResult(false), "s6", "hnmo"));
    }

    /// <summary>A database which can't be read is tried again; if that doesn't help, the server doesn't start.</summary>
    /// <param name="failures">How often the read fails.</param>
    /// <param name="starts">Whether the server starts.</param>
    [TestCase(1, true)]
    [TestCase(Program.DatabaseCheckMaxAttempts - 1, true)]
    [TestCase(Program.DatabaseCheckMaxAttempts, false)]
    public void UnreadableDatabaseIsTriedAgain(int failures, bool starts)
    {
        var reads = 0;
        Task<bool> ReadAsync(CancellationToken token) => ++reads <= failures
            ? Task.FromException<bool>(new DatabaseCheckFailedException("not reachable"))
            : Task.FromResult(false);

        Task StartAsync() => Program.ThrowIfWorldDataMovedAsync(ReadAsync, "s6", "hnmo", (_, _) => Task.CompletedTask);

        if (starts)
        {
            Assert.DoesNotThrowAsync(StartAsync);
            Assert.That(reads, Is.EqualTo(failures + 1));
        }
        else
        {
            Assert.That(Assert.ThrowsAsync<StartupCancelledException>(StartAsync)!.ExitCode, Is.EqualTo(1));
            Assert.That(reads, Is.EqualTo(Program.DatabaseCheckMaxAttempts));
        }
    }

    /// <summary>Only the old mode stops on moved data: with a database per season, the moved data is the right one.</summary>
    /// <param name="splitSeasonSix">Whether Season 6.3 has its own database.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void OnlyTheOldModeStopsOnMovedData(bool splitSeasonSix)
    {
        Assert.That(Program.MustNotStartOnMovedWorldData(splitSeasonSix), Is.EqualTo(!splitSeasonSix));
    }
}
