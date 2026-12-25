// <copyright file="FolderProcessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// The folder's install id and the computer's seats with several REAL processes at once (the programs of one launcher
/// start together: Season 6.3, Season 9, the Arena). Each process is <c>HNMO.FolderProbe</c>; nothing is mocked.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FolderProcessTests
{
    /// <summary>Stands for the start barrier in a probe's arguments: every probe is up before any of them begins.</summary>
    private const string StartSignal = "START";

    private DirectoryInfo _dir = null!;

    /// <summary>A fresh directory.</summary>
    [SetUp]
    public void SetUp() => this._dir = Directory.CreateTempSubdirectory("hnmo-folder-proc-");

    /// <summary>Removes it.</summary>
    [TearDown]
    public void TearDown()
    {
        try
        {
            this._dir.Delete(true);
        }
        catch (IOException)
        {
            // left behind in the temp folder
        }
    }

    /// <summary>Programs starting at the same moment all get the one install id, which is the one in the file.</summary>
    [Test]
    public void ProgramsStartingTogetherAgreeOnOneInstallId()
    {
        for (var round = 0; round < 6; round++)
        {
            var save = Path.Combine(this._dir.FullName, $"save{round}");
            var outputs = RunProbes(Enumerable.Range(0, 8).Select(_ => new[] { "installid", save, StartSignal }).ToList());
            var ids = outputs.Select(o => o.Trim()).Distinct().ToList();
            Assert.That(ids, Has.Count.EqualTo(1), $"round {round}: the programs got different ids: {string.Join(", ", ids)}");
            Assert.That(File.ReadAllText(Path.Combine(save, FolderIdentity.InstallIdFileName)).Trim(), Is.EqualTo(ids[0]), $"round {round}: the file holds another id");
        }
    }

    /// <summary>
    /// Two programs of one folder (one started earlier) and another folder, beating together at full speed: the earlier
    /// program's start is never lost to the later one, so the folder which started first always holds the seat and
    /// the other one never does.
    /// </summary>
    [Test]
    public void TheFolderRunningLongestKeepsItsSeatWhileProgramsBeatTogether()
    {
        var now = DateTime.UtcNow;
        const int rounds = 300;
        string[] Beat(string folder, DateTime started) => new[] { "seats", this._dir.FullName, "machine1", folder, "1", rounds.ToString(), StartSignal, started.Ticks.ToString() };
        var outputs = RunProbes(new List<string[]>
        {
            Beat("aaaa", now.AddMinutes(-10)),
            Beat("aaaa", now.AddMinutes(-1)),
            Beat("bbbb", now.AddMinutes(-5)),
        });

        for (var i = 0; i < 2; i++)
        {
            var lost = outputs[i].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split(',')).Where(f => f[1] != "1").ToList();
            Assert.That(lost, Is.Empty, $"program {i} of the longest running folder was told it has no seat in {lost.Count} of {rounds} beats (first: round {lost.FirstOrDefault()?[0]})");
        }

        var waiting = outputs[2].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split(',')).Where(f => f[1] != "0").ToList();
        Assert.That(waiting, Is.Empty, $"the later folder held the seat in {waiting.Count} of {rounds} beats");
        foreach (var output in outputs)
        {
            Assert.That(output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split(',')).Where(f => f[2] != "1"), Is.Empty, "a program's own seat file was missing right after its beat");
        }
    }

    /// <summary>
    /// Without a folder to write seats in: the four realms of one folder, started together, share its seat; a second folder gets none,
    /// also after the program that took the seat ended, until the last one is gone.
    /// </summary>
    [Test]
    public void RealmsOfOneFolderShareTheSeatWithoutAWritableFolder()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Ignore("macOS has no computer-wide slots; the fallback folder is used there.");
        }

        using var probes = new FallbackProbes(this._dir.FullName);
        Assert.That(probes.Start("aaaa", 4), Is.All.EqualTo("1"), "the realms of the first folder");
        var realms = probes.Running.ToList();
        Assert.That(probes.Start("bbbb", 2), Is.All.EqualTo("0"), "a second folder");
        foreach (var realm in realms.Take(3))
        {
            FallbackProbes.Stop(realm);
            Assert.That(probes.Start("bbbb", 1), Is.All.EqualTo("0"), "a second folder while a realm of the first runs");
        }

        Assert.That(probes.Start("aaaa", 1), Is.All.EqualTo("1"), "a realm started again");
        FallbackProbes.Stop(realms[3]);
        FallbackProbes.Stop(probes.Running[^1]);
        Assert.That(probes.Start("bbbb", 1), Is.All.EqualTo("1"), "the first folder is gone");
    }

    /// <summary>
    /// Without a folder to write seats in, the four realms of a folder take one seat of the plan, however close together they start:
    /// a plan for two folders lets the second one in and no third, a plan for one folder only the first.
    /// </summary>
    /// <param name="allowed">The folders of the plan.</param>
    [TestCase(2)]
    [TestCase(1)]
    public void RealmsStartedTogetherTakeOneSeatWithoutAWritableFolder(int allowed)
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Ignore("macOS has no computer-wide slots; the fallback folder is used there.");
        }

        for (var round = 1; round <= 10; round++)
        {
            using var probes = new FallbackProbes(this._dir.FullName, allowed);
            Assert.That(probes.Start("aaaa", 4), Is.All.EqualTo("1"), $"round {round}: the realms of the first folder");
            Assert.That(probes.Start("bbbb", 1), Is.All.EqualTo(allowed == 2 ? "1" : "0"), $"round {round}: a second folder");
            Assert.That(probes.Start("cccc", 1), Is.All.EqualTo("0"), $"round {round}: a third folder");
        }
    }

    /// <summary>
    /// The realms of a folder starting for the first time after an update, all at the same moment: the seasons the folder had are
    /// recorded once and stay, also when some of the programs can't read one of the databases.
    /// </summary>
    /// <param name="unreadable">The season half of the programs can't read; empty: all read everything.</param>
    [TestCase("")]
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public void RealmsOfOneFolderCheckingItsSeasonsTogether_KeepAllOfThem(string unreadable)
    {
        string[] all = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];
        const int folders = 6;
        var commands = new List<string[]>();
        for (var folder = 0; folder < folders; folder++)
        {
            Directory.CreateDirectory(Path.Combine(this._dir.FullName, $"save{folder}"));
            commands.AddRange(Enumerable.Range(0, 4).Select(program => new[]
            {
                "grandfather",
                Path.Combine(this._dir.FullName, $"store{folder}"),
                Path.Combine(this._dir.FullName, $"save{folder}"),
                string.Join(',', program % 2 == 0 ? all : all.Where(season => season != unreadable)),
                program % 2 == 0 ? string.Empty : unreadable,
                StartSignal,
            }));
        }

        RunProbes(commands);
        try
        {
            for (var folder = 0; folder < folders; folder++)
            {
                GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._dir.FullName, $"store{folder}");
                var later = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(Path.Combine(this._dir.FullName, $"save{folder}"), null, _ => new Pre108ProbeResult([], []));
                Assert.That(later.GrantedSeasons, Is.EquivalentTo(all), $"folder {folder}: a later start");
            }
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
        }
    }

    /// <summary>Of several writers of a file that must not exist yet exactly one wins, and the file is that writer's.</summary>
    [Test]
    public void AFileWhichMustNotExistYetIsWrittenOnce()
    {
        for (var round = 0; round < 200; round++)
        {
            var file = Path.Combine(this._dir.FullName, $"once{round}");
            using var together = new Barrier(4);
            var written = new bool[4];
            Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, writer =>
            {
                together.SignalAndWait(TimeSpan.FromSeconds(5));
                written[writer] = UnixStatePathGuard.TryWriteFile(file, [(byte)writer], overwrite: false);
            });
            Assert.That(written.Count(won => won), Is.EqualTo(1), $"round {round}");
            Assert.That(written[File.ReadAllBytes(file)[0]], Is.True, $"round {round}: the file is another writer's");
        }
    }

    private static string ProbeDll()
    {
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var configuration = Path.GetFileName(baseDirectory);
        var probe = Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "HNMO.FolderProbe", "bin", configuration, "HNMO.FolderProbe.dll"));
        Assert.That(File.Exists(probe), $"the probe program is not built: {probe}");
        return probe;
    }

    /// <summary>Starts the probes together and returns each one's output.</summary>
    private static List<string> RunProbes(List<string[]> commands)
    {
        var probe = ProbeDll();
        var barrier = Path.Combine(Path.GetTempPath(), "hnmo-probe-" + Guid.NewGuid().ToString("N"));
        var processes = commands.Select(arguments =>
        {
            var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            info.ArgumentList.Add(probe);
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument == StartSignal ? barrier : argument);
            }

            info.Environment["HNMO_DEVELOPER_HUB"] = "off";
            return Process.Start(info)!;
        }).ToList();
        var outputs = processes.Select(p => p.StandardOutput.ReadToEndAsync()).ToList();

        // A start time fixed in advance fails on a busy machine (a probe starts late and the others are done by then):
        // each probe says it is ready, and none begins before all of them are.
        var waited = Stopwatch.StartNew();
        while (Directory.GetFiles(Path.GetDirectoryName(barrier)!, Path.GetFileName(barrier) + ".ready.*").Length < processes.Count)
        {
            Assert.That(waited.Elapsed, Is.LessThan(TimeSpan.FromSeconds(90)), "the probes did not all start");
            Thread.Sleep(20);
        }

        File.WriteAllText(barrier, "go");
        var errors = processes.Select(p => p.StandardError.ReadToEndAsync()).ToList();
        var results = new List<string>();
        for (var i = 0; i < processes.Count; i++)
        {
            Assert.That(processes[i].WaitForExit(120_000), Is.True, "a probe did not finish");
            Assert.That(processes[i].ExitCode, Is.EqualTo(0), $"probe {i} failed: {errors[i].Result}");
            results.Add(outputs[i].Result);
            processes[i].Dispose();
        }

        foreach (var leftover in Directory.GetFiles(Path.GetDirectoryName(barrier)!, Path.GetFileName(barrier) + "*"))
        {
            File.Delete(leftover);
        }

        return results;
    }

    /// <summary>Programs of folders whose seats can't be written, all on one computer id; ended when this is disposed.</summary>
    private sealed class FallbackProbes : IDisposable
    {
        private readonly string _dir;
        private readonly string _blocker;
        private readonly string _machine = Guid.NewGuid().ToString("N")[..16];
        private readonly int? _allowed;

        public FallbackProbes(string dir, int? allowed = null)
        {
            (this._dir, this._allowed) = (dir, allowed);
            this._blocker = Path.Combine(dir, "blocker");
            File.WriteAllText(this._blocker, string.Empty);
        }

        public List<(Process Process, string Stop)> Running { get; } = [];

        public static void Stop((Process Process, string Stop) probe)
        {
            File.WriteAllText(probe.Stop, string.Empty);
            Assert.That(probe.Process.WaitForExit(60_000), Is.True, "a probe did not end");
        }

        /// <summary>Starts programs of a folder together and returns what each says about its seat.</summary>
        public List<string> Start(string folder, int count)
        {
            var barrier = Path.Combine(this._dir, "go-" + Guid.NewGuid().ToString("N"));
            var probes = Enumerable.Range(0, count).Select(_ =>
            {
                var stop = Path.Combine(this._dir, "stop-" + Guid.NewGuid().ToString("N"));
                var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
                string[] arguments = [ProbeDll(), "seat-fallback", this._blocker, this._machine, folder, stop, barrier];
                foreach (var argument in this._allowed is { } allowed ? [.. arguments, $"{allowed}"] : arguments)
                {
                    info.ArgumentList.Add(argument);
                }

                info.Environment["HNMO_DEVELOPER_HUB"] = "off";
                return (Process: Process.Start(info)!, Stop: stop);
            }).ToList();
            this.Running.AddRange(probes);
            var waited = Stopwatch.StartNew();
            while (Directory.GetFiles(this._dir, Path.GetFileName(barrier) + ".ready.*").Length < count)
            {
                Assert.That(waited.Elapsed, Is.LessThan(TimeSpan.FromSeconds(90)), "the probes did not all start");
                Thread.Sleep(20);
            }

            File.WriteAllText(barrier, "go");
            return probes.Select(p => p.Process.StandardOutput.ReadLine() ?? string.Empty).ToList();
        }

        public void Dispose()
        {
            foreach (var (process, _) in this.Running)
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit();
                }

                process.Dispose();
            }
        }
    }
}
