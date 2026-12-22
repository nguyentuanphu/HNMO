// <copyright file="ComputerWideSlot.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Net.Sockets;
using System.Threading;

/// <summary>
/// A named place only one program of the computer holds at a time, kept by the operating system without any file: it works with
/// a read-only disk, for every user, and is free as soon as its holder ends. Linux: a socket name (never connected to, no
/// network port); Windows: a named event.
/// </summary>
internal static class ComputerWideSlot
{
    /// <summary>How an attempt to take a slot ended.</summary>
    public enum Outcome
    {
        /// <summary>The slot is held by this program until the handle is disposed.</summary>
        Taken,

        /// <summary>Another program holds it.</summary>
        HeldElsewhere,

        /// <summary>This system has no such slots.</summary>
        Unavailable,
    }

    /// <summary>Tries to take a slot.</summary>
    /// <param name="name">The slot's name (letters, digits, dots and dashes).</param>
    /// <param name="handle">Holds the slot while it isn't disposed; <c>null</c> when it wasn't taken.</param>
    /// <returns>How it ended.</returns>
    public static Outcome TryTake(string name, out IDisposable? handle)
    {
        handle = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var created = new EventWaitHandle(false, EventResetMode.ManualReset, $@"Global\{name}", out var isNew);
                if (isNew)
                {
                    handle = created;
                    return Outcome.Taken;
                }

                created.Dispose();
                return Outcome.HeldElsewhere;
            }
            catch (UnauthorizedAccessException)
            {
                // It exists and belongs to another user.
                return Outcome.HeldElsewhere;
            }
            catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException)
            {
                return Outcome.Unavailable;
            }
        }

        if (!OperatingSystem.IsLinux())
        {
            return Outcome.Unavailable;
        }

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
}
