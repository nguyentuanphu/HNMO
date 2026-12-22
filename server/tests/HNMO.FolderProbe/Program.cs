// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.IO;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;

// Commands of the folder tests (one real process each; the folder tests start several at once):
//   installid <saveDir> <goAtUtcTicks | barrierPath>
//       waits until the given time, then prints the folder's install id (made if there is none).
//   seats <dir> <machine> <folder> <allowed> <rounds> <goAtUtcTicks | barrierPath> [startedUtcTicks]
//       waits, then beats <rounds> times as fast as it can; prints "round,holds,own-file-exists,since" per round.
//   seat-fallback <blockedDir> <machine> <folder> <stopPath> <barrierPath> [allowed]
//       waits, then prints whether the folder has a seat ("1" or "0") although its seats can't be written, and holds it until
//       the file <stopPath> is there. <allowed>: the folders of the plan (without it: no licence, so 1).
// Commands of the obfuscation tests (see JsonRoundTripProbe):
//   json-discord <assembly> <sourceDir>
//   json-client-update <assembly> <sourceDir> <workDir>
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
