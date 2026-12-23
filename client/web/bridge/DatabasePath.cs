// <copyright file="DatabasePath.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    private const string LinkPrefix = "HNMO-";

    private static readonly DatabasePathLinks Links = new(
        LinkFolders,
        CreateJunction,
        FitsSystemCodePage);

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

    // Both are the same for every user name and may be written by every user.
    private static IEnumerable<string> LinkFolders()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.CommonDocuments })
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length > 0)
            {
                yield return Path.Combine(path, "HNMO", "links");
            }
        }
    }

    private static bool FitsSystemCodePage(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        const uint systemCodePage = 0;
        const uint noBestFit = 0x400;
        return WideCharToMultiByte(systemCodePage, noBestFit, path, path.Length, IntPtr.Zero, 0, IntPtr.Zero, out var replaced) > 0 && !replaced;
    }

    // .NET makes symbolic links only, and those need administrator rights or the developer mode.
    private static void CreateJunction(string link, string target)
    {
        const uint genericWrite = 0x40000000;
        const uint shareAll = 0x7;
        const uint openExisting = 3;
        const uint openTheLinkItself = 0x02200000; // backup semantics (needed for a folder) + open reparse point
        const uint setReparsePoint = 0x000900A4;

        Directory.CreateDirectory(link);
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
    /// <param name="linkFolders">The folders which can hold links, the best first.</param>
    /// <param name="createLink">Makes a link (first argument) to a folder (second argument).</param>
    /// <param name="isReadable">Whether PostgreSQL can read a path without a link.</param>
    internal sealed class DatabasePathLinks(Func<IEnumerable<string>> linkFolders, Action<string, string> createLink, Func<string, bool> isReadable)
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
                if ((this._links.TryGetValue(target, out var link) && LeadsTo(link, target)) || this.TryFindOrMake(target, out link, out reason))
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
                + "Stop HNMO, move the whole HNMO folder to a place with plain letters only (for example C:\\HNMO) and start it again. Your save game moves with it. / "
                + $"HNMO không dùng được cơ sở dữ liệu trong thư mục này, vì tên thư mục có chữ mà cơ sở dữ liệu không đọc được: {full}. "
                + "Hãy dừng HNMO, chuyển cả thư mục HNMO đến nơi chỉ có chữ không dấu (ví dụ C:\\HNMO) rồi mở lại. Dữ liệu game đi theo thư mục."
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
                foreach (var folder in linkFolders())
                {
                    try
                    {
                        if (!Directory.Exists(folder))
                        {
                            continue;
                        }

                        foreach (var link in Directory.GetFileSystemEntries(folder, LinkPrefix + "*"))
                        {
                            if (new DirectoryInfo(link).LinkTarget is { } target && IsGone(target))
                            {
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
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        logger.LogDebug(ex, "The old folder links in {Folder} couldn't be cleaned up.", folder);
                    }
                }
            }
        }

        // A folder this user may not open is another user's HNMO, not a gone one.
        private static bool IsGone(string folder)
        {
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

        private static bool LeadsTo(string link, string target)
        {
            try
            {
                return new DirectoryInfo(link).LinkTarget is { } found
                       && string.Equals(Path.TrimEndingDirectorySeparator(found), Path.TrimEndingDirectorySeparator(target), StringComparison.OrdinalIgnoreCase)
                       && Directory.Exists(link);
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
            foreach (var folder in linkFolders().Where(f => Ascii.IsValid(f)))
            {
                for (var number = 1; number <= NamesPerFolder; number++)
                {
                    link = Path.Combine(folder, number == 1 ? name : $"{name}-{number}");
                    if (LeadsTo(link, target))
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
                        Directory.CreateDirectory(folder);
                        createLink(link, target);
                        if (LeadsTo(link, target))
                        {
                            return true;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or OverflowException)
                    {
                        reason = ex.Message;
                        break;
                    }
                }
            }

            link = null;
            return false;
        }
    }
}
