// <copyright file="ComputerWideSlot.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Net.Sockets;
using System.Threading;

/// <summary>
/// A named place only one HNMO folder of the computer holds at a time, kept by the operating system without any file: it works with
/// a read-only disk, for every user, and is free as soon as the last program of the folder ends. Linux: socket names (never
/// connected to, no network port); Windows: named events.
/// </summary>
/// <remarks>
/// The slot's own name decides which folder gets it. Beside it, every program of that folder holds a name with the folder's code, so
/// its other realms find the slot theirs, and it stays the folder's when the program that took it ends first.
/// </remarks>
internal static class ComputerWideSlot
{
    private const string LinuxNames = "/proc/net/unix";

    /// <summary>How an attempt to take a slot ended.</summary>
    public enum Outcome
    {
        /// <summary>The slot is held for this program's folder until the handle is disposed.</summary>
        Taken,

        /// <summary>Another program holds it.</summary>
        HeldElsewhere,

        /// <summary>This system has no such slots.</summary>
        Unavailable,
    }

    /// <summary>Tries to take a slot nobody holds.</summary>
    /// <param name="name">The slot's name (letters, digits and dashes).</param>
    /// <param name="folder">The folder's code (letters and digits).</param>
    /// <param name="handle">Holds the slot while it isn't disposed; <c>null</c> when it wasn't taken.</param>
    /// <returns>How it ended; <see cref="Outcome.HeldElsewhere"/> also for a slot of this folder, see <see cref="TryShare"/>.</returns>
    public static Outcome TryTake(string name, string folder, out IDisposable? handle)
    {
        handle = null;
        if (OperatingSystem.IsWindows())
        {
            EventWaitHandle? slot = null;
            try
            {
                slot = new EventWaitHandle(false, EventResetMode.ManualReset, $@"Global\{name}", out var isNew);
                if (isNew)
                {
                    handle = new Handles(slot, new EventWaitHandle(false, EventResetMode.ManualReset, $@"Global\{name}.{folder}"));
                    return Outcome.Taken;
                }

                slot.Dispose();
                return Outcome.HeldElsewhere;
            }
            catch (UnauthorizedAccessException)
            {
                // It exists and belongs to another user.
                slot?.Dispose();
                return Outcome.HeldElsewhere;
            }
            catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException)
            {
                slot?.Dispose();
                return Outcome.Unavailable;
            }
        }

        if (!OperatingSystem.IsLinux())
        {
            return Outcome.Unavailable;
        }

        var outcome = TryBind(name, out var bound);
        if (outcome != Outcome.Taken)
        {
            return outcome;
        }

        // Its own name first, then the look at the others: of two folders at the same moment at least one sees the other.
        if (TryBind(MemberNameOf(name, folder), out var member) == Outcome.Taken)
        {
            // The program that took the slot may be gone while others of its folder still run.
            if (FoldersAt(name).All(f => f == folder))
            {
                handle = new Handles(bound!, member!);
                return Outcome.Taken;
            }

            member!.Dispose();
        }

        bound!.Dispose();
        return Outcome.HeldElsewhere;
    }

    /// <summary>Joins a slot another program of the same folder holds.</summary>
    /// <param name="name">The slot's name.</param>
    /// <param name="folder">The folder's code.</param>
    /// <param name="handle">Keeps the slot the folder's while it isn't disposed; <c>null</c> when the folder doesn't hold it.</param>
    /// <returns><c>true</c>, if the folder holds the slot.</returns>
    public static bool TryShare(string name, string folder, out IDisposable? handle)
    {
        handle = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting($@"Global\{name}.{folder}", out var ofFolder))
                {
                    return false;
                }

                handle = new Handles(ofFolder, new EventWaitHandle(false, EventResetMode.ManualReset, $@"Global\{name}"));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
            {
                return false;
            }
        }

        if (!OperatingSystem.IsLinux() || !FoldersAt(name).Contains(folder) || TryBind(MemberNameOf(name, folder), out var member) != Outcome.Taken)
        {
            return false;
        }

        if (FoldersAt(name).Any(f => f != folder))
        {
            // The folder's last program just ended and another folder took the slot.
            member!.Dispose();
            return false;
        }

        handle = member;
        return true;
    }

    /// <summary>Whether only programs of other folders are known at a slot.</summary>
    /// <param name="name">The slot's name.</param>
    /// <param name="folder">The folder's code.</param>
    /// <returns><c>false</c> also where the system doesn't tell, or while the program that is taking the slot hasn't said its folder yet.</returns>
    public static bool IsAnotherFolders(string name, string folder)
        => OperatingSystem.IsLinux() && FoldersAt(name) is { Count: > 0 } folders && !folders.Contains(folder);

    private static string MemberNameOf(string name, string folder) => $"{name}.{folder}.{Guid.NewGuid().ToString("N")[..8]}";

    /// <summary>The folders whose programs hold a slot now; none where the system doesn't tell (the slot's own name still decides).</summary>
    private static List<string> FoldersAt(string name)
    {
        try
        {
            var start = $"@{name}.";
            return File.ReadLines(LinuxNames)
                .Select(line => line.IndexOf(start, StringComparison.Ordinal) is >= 0 and var at ? line[(at + start.Length)..].Split('.')[0] : null)
                .OfType<string>()
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static Outcome TryBind(string name, out IDisposable? handle)
    {
        handle = null;
        Socket? socket = null;
        try
        {
            // A leading zero character: the name lives in the system, not in the file system.
            socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Bind(new UnixDomainSocketEndPoint($"\0{name}"));
            handle = socket;
            return Outcome.Taken;
        }
        catch (SocketException ex)
        {
            socket?.Dispose();
            return ex.SocketErrorCode == SocketError.AddressAlreadyInUse ? Outcome.HeldElsewhere : Outcome.Unavailable;
        }
    }

    private sealed class Handles(IDisposable first, IDisposable second) : IDisposable
    {
        public void Dispose()
        {
            first.Dispose();
            second.Dispose();
        }
    }
}
