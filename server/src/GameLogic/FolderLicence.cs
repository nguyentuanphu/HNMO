// <copyright file="FolderLicence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>
/// The licence of this folder. It is kept with the hub's other data (<c>save/developer-hub.json</c>); versions up to 1.0.8 had it
/// in a file of its own (<see cref="PlayerLicense.FileName"/>). Such a file is taken over once; the launcher takes it away
/// afterwards, when no update can go back to the version which needs it.
/// </summary>
/// <remarks>What is stored is no proof of anything: the signature and the computer are checked at each use, as with the file.</remarks>
public static class FolderLicence
{
    private const int ReadAttempts = 5;

    /// <summary>Gets the places where versions up to 1.0.8 looked for the file, the first one that exists counts.</summary>
    /// <param name="serverDirectory">The folder of the server's program.</param>
    /// <param name="configuredPath">The path in the host settings, if any.</param>
    /// <returns>The full paths.</returns>
    public static IReadOnlyList<string> OldFiles(string serverDirectory, string? configuredPath)
        => FolderLicenceFiles.OldFiles(Path.GetFullPath(Path.Combine(serverDirectory, "..")), serverDirectory, configuredPath);

    /// <summary>Gets the licence of this folder, and takes over a file of an earlier version.</summary>
    /// <param name="oldFiles">The places of the file (<see cref="OldFiles"/>).</param>
    /// <param name="isUnreadable">Whether there is a licence, but another program holds the file it is in.</param>
    /// <param name="wait">The wait between two tries to read a file which is held.</param>
    /// <returns>The licence's text as bytes; <c>null</c> without one.</returns>
    public static byte[]? Read(IEnumerable<string> oldFiles, out bool isUnreadable, TimeSpan? wait = null)
    {
        ArgumentNullException.ThrowIfNull(oldFiles);
        var stored = ReadStored(out isUnreadable, wait);
        if (stored is not null && DeveloperHub.StateFile is { } stateFile)
        {
            FolderLicenceFiles.RenewCopy(stateFile);
        }

        if (oldFiles.FirstOrDefault(File.Exists) is not { } file)
        {
            return stored;
        }

        var bytes = ReadFile(file, out var isFileUnreadable, wait);
        if (bytes is null)
        {
            isUnreadable = stored is null && (isUnreadable || isFileUnreadable);
            return stored;
        }

        if (isUnreadable)
        {
            // Without the stored licence nobody knows whether the file is older than it.
            return null;
        }

        if (!IsNew(bytes, stored))
        {
            if (stored is not null && IsOlderCopy(bytes, stored))
            {
                // The same licence, not newer: it is known from now on, so the file isn't needed any more.
                TryStore(Encoding.UTF8.GetString(stored), HashOf(bytes));
            }

            return stored ?? bytes;
        }

        TryStore(Encoding.UTF8.GetString(bytes), HashOf(bytes));
        return bytes;
    }

    /// <summary>Stores a licence as the one of this folder.</summary>
    /// <param name="licence">The licence's text.</param>
    /// <exception cref="IOException">It couldn't be stored; the one from before stays.</exception>
    public static void Store(string licence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(licence);
        if (!TryStore(licence, null))
        {
            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            throw new HostVisibleIOException(isVi
                ? "Không thể lưu gói dịch vụ vào thư mục save của máy chủ. Không có gì thay đổi; vui lòng thử lại."
                : "The plan could not be saved in the server's save folder. Nothing was changed; please try again.");
        }
    }

    // Written, and read back from the disk: the file of the earlier version goes only when this one is really there.
    private static bool TryStore(string licence, string? takenFile)
    {
        try
        {
            DeveloperHub.ChangeState(state =>
            {
                state.Licence = licence;
                state.TakenLicenceFile = takenFile ?? state.TakenLicenceFile;
            });
            if (DeveloperHub.StateFile is not { } stateFile)
            {
                return true;
            }

            // Another season may have stored a newer one meanwhile, so any licence counts here.
            if (DeveloperHub.ReadState().Licence is not { Length: > 0 } || FolderLicenceFiles.ReadStored(stateFile) is not { Length: > 0 })
            {
                return false;
            }

            // A second copy for the case that the state file gets damaged; without it the plan would be gone with it.
            FolderLicenceFiles.RenewCopy(stateFile);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static byte[]? ReadStored(out bool isUnreadable, TimeSpan? wait)
    {
        isUnreadable = false;
        if (DeveloperHub.StateFile is not { } stateFile)
        {
            return DeveloperHub.ReadState().Licence is { Length: > 0 } inMemory ? Encoding.UTF8.GetBytes(inMemory) : null;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return FolderLicenceFiles.ReadStored(stateFile) is { Length: > 0 } licence ? Encoding.UTF8.GetBytes(licence) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= ReadAttempts)
                {
                    isUnreadable = true;
                    return null;
                }

                Thread.Sleep(wait ?? TimeSpan.FromMilliseconds(200));
            }
        }
    }

    // A file which was taken over before is no news, also when the hub sent another licence since. A new one counts when it is
    // a licence which can be used here; without a stored licence, any licence (one for another computer is dealt with later).
    private static bool IsNew(byte[] file, byte[]? stored)
    {
        if (DeveloperHub.StateFile is null || DeveloperHub.ReadState().TakenLicenceFile == HashOf(file))
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(file);
        if (DeveloperHub.LicenceIdOf(text) is null)
        {
            return false;
        }

        if (stored is null)
        {
            return true;
        }

        return DeveloperHub.MayReplace(Encoding.UTF8.GetString(stored), text)
            && LicensedPlayerLimit.IsUsableHere(file, DateTime.UtcNow);
    }

    private static bool IsOlderCopy(byte[] file, byte[] stored)
        => DeveloperHub.StateFile is not null
            && DeveloperHub.ReadState().TakenLicenceFile != HashOf(file)
            && DeveloperHub.LicenceIdOf(Encoding.UTF8.GetString(file)) is { } id
            && id == DeveloperHub.LicenceIdOf(Encoding.UTF8.GetString(stored));

    private static string HashOf(byte[] file) => FolderLicenceFiles.HashOf(file);

    private static byte[]? ReadFile(string path, out bool isUnreadable, TimeSpan? wait)
    {
        isUnreadable = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= ReadAttempts)
                {
                    isUnreadable = true;
                    return null;
                }

                Thread.Sleep(wait ?? TimeSpan.FromMilliseconds(200));
            }
        }
    }
}
