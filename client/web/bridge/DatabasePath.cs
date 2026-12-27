// <copyright file="DatabasePath.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

/// <summary>
/// The paths PostgreSQL's programs get. On Windows they read a path in the system's code page only, so a folder with other
/// letters (e.g. Vietnamese ones) can't hold a database. Such a path is given to them through a folder link (a junction,
/// which needs no administrator rights) with a plain name: the files stay where they are. Everything else in HNMO uses the
/// real path.
/// </summary>
public static class DatabasePath
{
    private const string LinkPrefix = "HNMO-link-";

    private static readonly DatabasePathLinks Links = new(
        () => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        (link, target) =>
        {
            if (OperatingSystem.IsWindows())
            {
                CreateJunction(link, target);
            }
        },
        FitsSystemCodePage,
        CanBeLinked,
        link => OperatingSystem.IsWindows() && IsOwnLink(link));

    /// <summary>
    /// Gets the path to give to a PostgreSQL program.
    /// </summary>
    /// <param name="path">The real path.</param>
    /// <returns>The same path, or the one through the link when the path has letters PostgreSQL may not read.</returns>
    /// <exception cref="InvalidOperationException">No link could be made; the message tells the host what to do.</exception>
    public static string For(string path) => OperatingSystem.IsWindows() ? Links.For(path) : path;

    /// <summary>
    /// Removes the links whose folder is gone. It never touches a folder which isn't a link.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public static void RemoveLeftOverLinks(ILogger logger)
    {
        if (OperatingSystem.IsWindows())
        {
            Links.RemoveLeftOver(logger);
        }
    }

    private static bool FitsSystemCodePage(string path)
    {
        const uint utf8 = 65001;
        if (!OperatingSystem.IsWindows() || GetACP() == utf8)
        {
            return true;
        }

        const uint systemCodePage = 0;
        const uint noBestFit = 0x400;
        return WideCharToMultiByte(systemCodePage, noBestFit, path, path.Length, IntPtr.Zero, 0, IntPtr.Zero, out var replaced) > 0 && !replaced;
    }

    // A junction can't lead to another computer.
    private static bool CanBeLinked(string folder)
    {
        if (folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var target = HNMO.Interfaces.DiskSpaceHelper.ResolveDriveQueryDirectory(folder) ?? Path.GetFullPath(folder);
            return new DriveInfo(target).DriveType != DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    // .NET makes symbolic links only, and those need administrator rights or the developer mode. The folder is made for
    // this user alone before it becomes a link, so that nothing of the target's permissions is touched.
    [SupportedOSPlatform("windows")]
    private static void CreateJunction(string link, string target)
    {
        const uint genericWrite = 0x40000000;
        const uint shareAll = 0x7;
        const uint openExisting = 3;
        const uint openTheLinkItself = 0x02200000; // backup semantics (needed for a folder) + open reparse point
        const uint setReparsePoint = 0x000900A4;

        using var user = WindowsIdentity.GetCurrent();
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var owner in LinkOwners(user))
        {
            security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
        }

        new DirectoryInfo(link).Create(security);
        try
        {
            using var handle = CreateFileW(link, genericWrite, shareAll, IntPtr.Zero, openExisting, openTheLinkItself, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var data = JunctionData(target);
            if (!DeviceIoControl(handle, setReparsePoint, data, data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        catch
        {
            Directory.Delete(link, recursive: false);
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<SecurityIdentifier> LinkOwners(WindowsIdentity user) =>
    [
        user.User ?? throw new UnauthorizedAccessException("The Windows user is unknown."),
        new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
    ];

    // The owner of the link itself, not of the folder it leads to.
    [SupportedOSPlatform("windows")]
    private static bool IsOwnLink(string link)
    {
        const uint readControl = 0x00020000;
        const uint shareAll = 0x7;
        const uint openExisting = 3;
        const uint openTheLinkItself = 0x02200000;
        const int fileObject = 1;
        const int ownerInformation = 1;

        using var handle = CreateFileW(link, readControl, shareAll, IntPtr.Zero, openExisting, openTheLinkItself, IntPtr.Zero);
        if (handle.IsInvalid
            || GetSecurityInfo(handle, fileObject, ownerInformation, out var owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var descriptor) != 0)
        {
            return false;
        }

        try
        {
            using var user = WindowsIdentity.GetCurrent();
            return LinkOwners(user).Contains(new SecurityIdentifier(owner));
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    /// <summary>
    /// The data of a junction (REPARSE_DATA_BUFFER, mount point): tag, length, and the target twice (for the system and to show).
    /// </summary>
    /// <param name="target">The folder it leads to.</param>
    /// <returns>The data.</returns>
    internal static byte[] JunctionData(string target)
    {
        const uint mountPointTag = 0xA0000003;
        var system = Encoding.Unicode.GetBytes(@"\??\" + target);
        var shown = Encoding.Unicode.GetBytes(target);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(mountPointTag);
        writer.Write(checked((ushort)(8 + system.Length + 2 + shown.Length + 2)));
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)system.Length);
        writer.Write((ushort)(system.Length + 2));
        writer.Write((ushort)shown.Length);
        writer.Write(system);
        writer.Write((ushort)0);
        writer.Write(shown);
        writer.Write((ushort)0);
        writer.Flush();
        return stream.ToArray();
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetACP();

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("advapi32.dll")]
    private static extern uint GetSecurityInfo(SafeFileHandle handle, int objectType, int information, out IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl, out IntPtr descriptor);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int WideCharToMultiByte(uint codePage, uint flags, string text, int length, IntPtr output, int outputLength, IntPtr defaultCharacter, [MarshalAs(UnmanagedType.Bool)] out bool replaced);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputLength, IntPtr output, int outputLength, out int returned, IntPtr overlapped);

    /// <summary>
    /// Makes, finds and removes the links; the system's part is given to it, so that it can be tested on every system.
    /// </summary>
    /// <param name="linkFolder">The folder which holds the links.</param>
    /// <param name="createLink">Makes a link (first argument) to a folder (second argument).</param>
    /// <param name="isReadable">Whether PostgreSQL can read a path without a link.</param>
    /// <param name="canBeLinked">Whether a link can lead to a folder.</param>
    /// <param name="isOwnLink">Whether a link was made by this user or an administrator; another one is never used or removed.</param>
    internal sealed class DatabasePathLinks(Func<string> linkFolder, Action<string, string> createLink, Func<string, bool> isReadable, Func<string, bool> canBeLinked, Func<string, bool> isOwnLink)
    {
        private const int NamesPerFolder = 3;

        private readonly Lock _lock = new();

        private readonly Dictionary<string, string> _links = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Gets the path to give to a PostgreSQL program.
        /// </summary>
        /// <param name="path">The real path.</param>
        /// <returns>The same path or the one through a link.</returns>
        public string For(string path)
        {
            var full = Path.GetFullPath(path);
            if (Ascii.IsValid(full))
            {
                return path;
            }

            // The link leads to the last folder with such letters: everything below it has a plain path then. A file's own
            // name is never replaced.
            var target = full;
            for (var parent = Path.GetDirectoryName(full); ; parent = Path.GetDirectoryName(parent))
            {
                if (parent is null || !Ascii.IsValid(full[parent.Length..]))
                {
                    break;
                }

                target = parent;
            }

            if (!Directory.Exists(target))
            {
                target = Path.GetDirectoryName(target) ?? target;
            }

            string? reason = null;
            lock (this._lock)
            {
                if ((this._links.TryGetValue(target, out var link) && this.LeadsTo(link, target)) || this.TryFindOrMake(target, out link, out reason))
                {
                    this._links[target] = link!;
                    var linked = link + full[target.TrimEnd(Path.DirectorySeparatorChar).Length..];
                    if (Ascii.IsValid(linked) || isReadable(linked))
                    {
                        return linked;
                    }

                    reason = null;
                }
            }

            if (isReadable(full))
            {
                return path;
            }

            throw new InvalidOperationException(
                $"HNMO can't use its database in this folder, because the folder's name has letters the database can't read: {full}. "
                + "Stop HNMO, move the whole HNMO folder to a place with plain letters only (for example a folder HNMO directly on the drive) and start it again. Your save game moves with it. / "
                + $"HNMO không dùng được cơ sở dữ liệu trong thư mục này, vì tên thư mục có chữ mà cơ sở dữ liệu không đọc được: {full}. "
                + "Hãy dừng HNMO, chuyển cả thư mục HNMO đến nơi chỉ có chữ không dấu (ví dụ thư mục HNMO nằm ngay trong ổ đĩa) rồi mở lại. Dữ liệu game đi theo thư mục."
                + (reason is null ? string.Empty : $" ({reason})"));
        }

        /// <summary>
        /// Removes the links whose folder is gone.
        /// </summary>
        /// <param name="logger">The logger.</param>
        public void RemoveLeftOver(ILogger logger)
        {
            lock (this._lock)
            {
                string[] links;
                try
                {
                    links = Directory.GetFileSystemEntries(linkFolder(), LinkPrefix + "*");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    logger.LogDebug(ex, "The old folder links couldn't be looked up.");
                    return;
                }

                foreach (var link in links)
                {
                    try
                    {
                        if (new DirectoryInfo(link).LinkTarget is not { } target || !IsGone(target) || !isOwnLink(link))
                        {
                            continue;
                        }

                        if (File.GetAttributes(link).HasFlag(FileAttributes.Directory))
                        {
                            Directory.Delete(link, recursive: false);
                        }
                        else
                        {
                            File.Delete(link); // how Linux shows a link which leads nowhere
                        }

                        logger.LogInformation("Removed the database's folder link {Link}: its folder is gone.", link);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        logger.LogDebug(ex, "The old folder link {Link} couldn't be removed.", link);
                    }
                }
            }
        }

        // A folder this user may not open is another user's HNMO, not a gone one; a drive which isn't there may come back.
        private static bool IsGone(string folder)
        {
            if (Path.GetPathRoot(folder) is not { Length: > 0 } root || !Directory.Exists(root))
            {
                return false;
            }

            try
            {
                _ = File.GetAttributes(folder);
                return false;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return true;
            }
        }

        // Whether the folder behind a link can be read: Windows says that a link exists even when it leads nowhere.
        private static bool Opens(string link)
        {
            using var entries = Directory.EnumerateFileSystemEntries(link).GetEnumerator();
            _ = entries.MoveNext();
            return true;
        }

        private bool LeadsTo(string link, string target)
        {
            try
            {
                return new DirectoryInfo(link).LinkTarget is { } found
                       && string.Equals(Path.TrimEndingDirectorySeparator(found), Path.TrimEndingDirectorySeparator(target), StringComparison.OrdinalIgnoreCase)
                       && isOwnLink(link)
                       && Opens(link);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private bool TryFindOrMake(string target, out string? link, out string? reason)
        {
            reason = null;
            var name = LinkPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ToUpperInvariant())))[..16];
            var folder = linkFolder();
            if (folder.Length == 0 || !Ascii.IsValid(folder) || !canBeLinked(target))
            {
                link = null;
                return false;
            }

            for (var number = 1; number <= NamesPerFolder; number++)
            {
                link = Path.Combine(folder, number == 1 ? name : $"{name}-{number}");
                if (this.LeadsTo(link, target))
                {
                    return true;
                }

                if (Path.Exists(link) || new DirectoryInfo(link).LinkTarget is not null)
                {
                    // Something else has this name; it isn't ours to remove.
                    continue;
                }

                try
                {
                    createLink(link, target);
                    if (this.LeadsTo(link, target))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or OverflowException or PrivilegeNotHeldException)
                {
                    reason = ex.Message;
                    break;
                }
            }

            link = null;
            return false;
        }
    }
}
