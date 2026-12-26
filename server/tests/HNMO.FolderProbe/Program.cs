// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;

// Commands of the folder tests (one real process each; the folder tests start several at once):
//   installid <saveDir> <goAtUtcTicks | barrierPath>
//       waits until the given time, then prints the folder's install id (made if there is none).
//   seats <dir> <machine> <folder> <allowed> <rounds> <goAtUtcTicks | barrierPath> [startedUtcTicks]
//       waits, then beats <rounds> times as fast as it can; prints "round,holds,own-file-exists,since" per round.
//   seat-fallback <blockedDir> <machine> <folder> <stopPath> <barrierPath> [allowed]
//       waits, then prints whether the folder has a seat ("1" or "0") although its seats can't be written, and holds it until
//       the file <stopPath> is there. <allowed>: the folders of the plan (without it: no licence, so 1).
//   grandfather <storeDir> <saveDir> <found> <unknown> <barrierPath>
//       waits, then makes the first-start check of the folder's seasons (comma-separated lists of what its databases told).
// Commands of the state file tests (one program of the folder each):
//   state-count <file> <ownSection> <rounds> <barrierPath>
//       waits, then writes its own section and adds one to the section "shared", <rounds> times.
//   state-run <file> <ownSection> <readSection> <barrierPath> <stopPath>
//       removes the section "obsolete" and writes its own section until <stopPath> exists; prints the last number written,
//       and then the other section as it sees it.
//   state-lock <file> <barrierPath>
//       holds the file's lock until the barrier is made.
// Commands of the obfuscation tests (see JsonRoundTripProbe):
//   json-discord <assembly> <sourceDir>
//   json-client-update <assembly> <sourceDir> <workDir>
// Command of the native security library's test:
//   native-first-call <library> <manifest> <signature> <publicKeyPem>
//       loads the library, checks the signed list as the first thing, prints "status,entries", and does it once more after releasing it.
var command = args.Length > 0 ? args[0] : string.Empty;
switch (command)
{
    case "installid":
        WaitFor(args[2]);
        Console.WriteLine(FolderIdentity.ReadOrCreateInstallId(args[1]));
        return 0;
    case "seats":
        var started = args.Length > 7 ? new DateTime(long.Parse(args[7]), DateTimeKind.Utc) : (DateTime?)null;
        var seats = new FolderSeats(args[1], args[2], args[3], "/probe/" + args[3], null, started);
        var allowed = int.Parse(args[4]);

        // One beat before the start signal: this program's start is in the files (and the runtime is warm) before any
        // program begins, so a program that is slow to get going can't leave the others to line up without it.
        seats.Refresh(allowed);
        WaitFor(args[6]);
        for (var round = 0; round < int.Parse(args[5]); round++)
        {
            var result = seats.Refresh(allowed);
            Console.WriteLine($"{round},{(result.HasSeat ? 1 : 0)},{(File.Exists(seats.OwnFile) ? 1 : 0)}");
        }

        return 0;
    case "seat-fallback":
        FolderSeat.Configure(new FolderSeats(args[1], args[2], args[3], "/probe/" + args[3]), null);
        if (args.Length > 6)
        {
            var plan = new PlayerLicense(true, 50, "probe", null, "ok", Folders: int.Parse(args[6]));
            DeveloperHub.LicenceFile = "probe";
            LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => plan);
        }

        WaitFor(args[5]);
        Console.WriteLine(FolderSeat.Evaluate(DateTime.UtcNow).HasSeat ? "1" : "0");
        while (!File.Exists(args[4]))
        {
            Thread.Sleep(20);
        }

        return 0;
    case "grandfather":
        typeof(GrandfatherSealStore).GetProperty("StoreDirectoryOverrideForTests", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, args[1]);
        var databases = new Pre108ProbeResult(
            args[3].Split(',', StringSplitOptions.RemoveEmptyEntries),
            args[4].Split(',', StringSplitOptions.RemoveEmptyEntries));
        WaitFor(args[5]);
        Console.WriteLine(string.Join(',', GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(args[2], null, _ => databases).GrantedSeasons));
        return 0;
    case "state-count":
        var counting = HnmoStateStore.OpenShared(args[1])!;
        WaitFor(args[4]);
        for (var number = 1; number <= int.Parse(args[3]); number++)
        {
            counting.WriteSection(args[2], number, JsonSerializerOptions.Default);
            counting.UpdateSection<int>("shared", count => count + 1, JsonSerializerOptions.Default);
            Thread.Sleep(1); // No real program saves without a pause, and the lock has no queue.
        }

        return 0;
    case "state-run":
        var running = HnmoStateStore.OpenShared(args[1])!;
        WaitFor(args[4]);
        running.RemoveSection("obsolete");
        var written = 0;
        while (!File.Exists(args[5]))
        {
            // As long a pause as the write took: on a slow disk the file would be held nearly all the time otherwise.
            var write = System.Diagnostics.Stopwatch.StartNew();
            running.WriteSection(args[2], ++written, JsonSerializerOptions.Default);
            Thread.Sleep((int)Math.Max(1, write.ElapsedMilliseconds));
        }

        Console.WriteLine(written);
        Console.WriteLine(running.ReadSection<JsonElement>(args[3], JsonSerializerOptions.Default).GetRawText());
        return 0;
    case "native-first-call":
        for (var round = 0; round < 5; round++)
        {
            using (var bridge = NativeSecurityBridge.Create(args[1], requireNative: true))
            {
                var status = bridge.VerifyManifestSignatureAndStructure(File.ReadAllBytes(args[2]), File.ReadAllBytes(args[3]), File.ReadAllBytes(args[4]), IntegritySignatureMode.RawManifest, out var entries);
                Console.WriteLine($"{status},{entries}");
            }

            GC.Collect();
            Thread.Sleep(100);
        }

        return 0;
    case "state-lock":
        using (SharedStateFile.Lock(args[1]) ?? throw new IOException("The lock is taken."))
        {
            WaitFor(args[2]);
        }

        return 0;
    case "json-discord":
        Console.WriteLine(await JsonRoundTripProbe.SendDiscordMessageAsync(args[1], args[2]).ConfigureAwait(false));
        return 0;
    case "json-client-update":
        Console.WriteLine(await JsonRoundTripProbe.ContinueClientUpdateAsync(args[1], args[2], args[3]).ConfigureAwait(false));
        return 0;
    default:
        Console.Error.WriteLine("unknown command");
        return 2;
}

static void WaitFor(string start)
{
    if (long.TryParse(start, out var ticks))
    {
        var go = new DateTime(ticks, DateTimeKind.Utc);
        while (DateTime.UtcNow < go)
        {
            Thread.SpinWait(1000);
        }

        return;
    }

    // A path: say this program is up, then wait until the test has seen all of them and made the file.
    File.WriteAllText($"{start}.ready.{Environment.ProcessId}", string.Empty);
    while (!File.Exists(start))
    {
        Thread.SpinWait(1000);
    }
}
